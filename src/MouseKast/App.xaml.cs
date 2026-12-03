using System.Windows;
using System.Windows.Threading;
using MouseKast.Input;
using MouseKast.Overlay;
using MouseKast.Settings;
using MouseKast.Zoom;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace MouseKast;

public partial class App : Application, ISettingsHost
{
    private const int VK_ESCAPE = 0x1B;
    private const int VK_UP = 0x26;
    private const int VK_DOWN = 0x28;

    private readonly LiveZoom _live = new();
    private int _liveUpId, _liveDownId;

    private HotkeyManager? _hotkeys;
    private bool _hotkeysSuspended;
    /// <summary>Atajos que Windows no dejó registrar: se detectan con el hook de teclado.</summary>
    private readonly List<(Hotkey Key, Action Action)> _fallbackHotkeys = [];
    /// <summary>Momentos de las últimas pulsaciones de Esc (salida de emergencia del zoom).</summary>
    private readonly Queue<DateTime> _escPresses = new();
    private ZoomWindow? _zoom;
    private bool _zoomStarting;
    private IntPtr _focusBeforeZoom;

    private Mutex? _singleInstance;
    private AppSettings _settings = null!;
    private OverlayViewModel _vm = null!;
    private OverlayWindow _window = null!;
    private SettingsWindow? _settingsWindow;
    private KeyboardHook? _hook;
    private MouseHook? _mouseHook;
    private ClickRippleWindow? _ripple;
    private readonly ComboTracker _tracker = new();
    private DispatcherTimer? _timer;
    private DispatcherTimer? _saveTimer;
    private Forms.NotifyIcon? _tray;
    private Forms.ToolStripMenuItem? _menuZoom, _menuLive, _menuMove, _menuVertical, _menuPause, _menuMouse, _menuRipple;
    private bool _paused;

    public AppSettings Settings => _settings;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstance = new Mutex(true, "MouseKast.SingleInstance", out bool isNew);
        if (!isNew)
        {
            MessageBox.Show("MouseKast ya se está ejecutando (revisa el ícono junto al reloj).", "MouseKast");
            Shutdown();
            return;
        }

        // Si la app falla con el zoom en vivo activo, devolver la pantalla a tamaño normal.
        DispatcherUnhandledException += (_, args) =>
        {
            Log.Write("Error no controlado: " + args.Exception);
            _live.Dispose();
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            Log.Write("Error fatal: " + args.ExceptionObject);
            _live.Dispose();
        };

        // Si la vez anterior se cerró de golpe durante el zoom en vivo, devolver el puntero de Windows.
        MouseKast.Zoom.ZoomCursor.RestoreIfNeeded();
        StartupHelper.MigrateLegacy();

        _settings = AppSettings.Load();
        ThemeManager.Apply(_settings);

        _vm = new OverlayViewModel(_settings);
        _window = new OverlayWindow(_settings, _vm);
        _window.PanelStateChanged += SyncTray;
        _window.Show();

        _tracker.MergeTyping = _settings.JoinTypedText;
        _tracker.PendingChanged += mods => { if (!_paused) _vm.ShowPending(mods); };
        _tracker.TextTyped += s => { if (!_paused) _vm.ShowText(s); };
        _tracker.ComboPressed += OnCombo;

        try
        {
            _hook = new KeyboardHook();
            // Procesar en el mismo orden pero sin bloquear el hook del sistema.
            _hook.KeyChanged += ev => Dispatcher.BeginInvoke(() => _tracker.Handle(ev));
            _mouseHook = new MouseHook();
            _mouseHook.MouseChanged += ev => Dispatcher.BeginInvoke(() => OnMouse(ev));
            // Ctrl+rueda dentro del zoom en vivo cambia el nivel (y no hace scroll en el programa de abajo).
            _mouseHook.WheelFilter = delta =>
            {
                if (!_live.IsActive || (Native.GetKeyState(0x11) & 0x8000) == 0) return false;
                _live.ZoomBy(delta > 0 ? LiveZoom.Step : 1 / LiveZoom.Step);
                return true;
            };
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "MouseKast", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown();
            return;
        }

        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Render, (_, _) => _vm.Tick(), Dispatcher);
        _timer.Start();

        // Guardar los ajustes con un pequeño retraso (los deslizadores cambian muchas veces por segundo).
        _saveTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(500), DispatcherPriority.Background, (_, _) =>
        {
            _saveTimer!.Stop();
            _settings.Save();
        }, Dispatcher);

        _ripple = new ClickRippleWindow();
        _ripple.Show();

        // El panel y el círculo no se amplían en el zoom en vivo: se dibujan encima, nítidos.
        _live.GetExcludedWindows = () => [_window.Handle, _ripple?.Handle ?? IntPtr.Zero];
        _live.Started += () =>
        {
            Native.BringToTop(_window.Handle);
            Native.BringToTop(_ripple?.Handle ?? IntPtr.Zero);
        };
        _live.Ended += () =>
        {
            _hotkeys?.Unregister(_liveUpId);
            _hotkeys?.Unregister(_liveDownId);
            _liveUpId = _liveDownId = 0;
            _settings.LiveZoomLevel = _live.ChosenLevel;
            _settings.Save();
        };
        // Guardar el nivel en cuanto cambia (no solo al salir), así no se pierde nunca.
        _live.LevelChanged += () =>
        {
            _settings.LiveZoomLevel = _live.ChosenLevel;
            _saveTimer?.Stop();
            _saveTimer?.Start();
        };

        CreateTray();
        _hotkeys = new HotkeyManager();
        var failed = ApplyHotkeys();

        _vm.ShowInfo($"MouseKast activo · {_settings.HotkeyMovePanel} para mover el panel");
        foreach (var f in failed)
            _vm.ShowInfo($"⚠ {f} lo usa otro programa (¿ZoomIt abierto?). Cámbialo en Ajustes.");

        // "MouseKast.exe --ajustes" (o --ajustes=N para abrir en la sección N) abre la ventana de ajustes al iniciar.
        var arg = e.Args.FirstOrDefault(a => a.StartsWith("--ajustes", StringComparison.OrdinalIgnoreCase));
        if (arg != null)
        {
            OpenSettings();
            if (arg.Split('=') is [_, var n] && int.TryParse(n, out int page)) _settingsWindow?.SelectPage(page);
        }
    }

    // ---------------- Ajustes (ISettingsHost) ----------------

    public void ApplySettings()
    {
        ThemeManager.Apply(_settings);
        _tracker.MergeTyping = _settings.JoinTypedText;
        _window.RefreshLayout();
        SyncTray();
        _saveTimer?.Stop();
        _saveTimer?.Start();
    }

    public IReadOnlyList<string> ApplyHotkeys()
    {
        var failed = new List<string>();
        if (_hotkeys is null) return failed;

        _hotkeys.UnregisterAll();
        _fallbackHotkeys.Clear();
        _liveUpId = _liveDownId = 0;
        if (_hotkeysSuspended) return failed;

        void Reg(Hotkey hk, Action action)
        {
            if (hk.IsEmpty) return;
            if (!_hotkeys.Register(hk.Mods, (uint)hk.Vk, action))
            {
                // Respaldo: el hook de teclado igual detecta la combinación y ejecuta la acción,
                // así nunca te quedas sin poder salir del zoom.
                _fallbackHotkeys.Add((hk, action));
                failed.Add(hk.ToString());
                Log.Write($"No se pudo registrar el atajo {hk}; se usará el respaldo del hook");
            }
        }

        Reg(_settings.HotkeyZoom, ToggleZoom);
        Reg(_settings.HotkeyLiveZoom, ToggleLiveZoom);
        Reg(_settings.HotkeyMovePanel, StartMovePanel);
        Reg(_settings.HotkeyPause, () => Paused = !Paused);
        if (_live.IsActive) RegisterLiveZoomKeys();

        SyncTray();
        return failed;
    }

    public void SuspendHotkeys(bool suspend)
    {
        _hotkeysSuspended = suspend;
        ApplyHotkeys();
    }

    public void StartMovePanel() => _window.SetEditMode(!_window.IsEditMode);

    public void SetCorner(bool right, bool bottom)
    {
        _window.SetCorner(right, bottom, _settings.CornerMargin);
        _saveTimer?.Stop();
        _saveTimer?.Start();
    }

    public bool Paused
    {
        get => _paused;
        set
        {
            if (_paused == value) return;
            _paused = value;
            _tracker.Reset();
            _vm.Clear();
            _vm.ShowInfo(value ? $"⏸ Captura en pausa ({_settings.HotkeyPause} para reanudar)" : "▶ Captura activa");
            SyncTray();
        }
    }

    private void OpenSettings()
    {
        if (_settingsWindow is { IsLoaded: true })
        {
            _settingsWindow.Activate();
            return;
        }
        _settingsWindow = new SettingsWindow(this);
        _settingsWindow.Closed += (_, _) =>
        {
            _settingsWindow = null;
            _settings.Save();
        };
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    // ---------------- Zoom ----------------

    /// <summary>
    /// Zoom en vivo: la pantalla sigue funcionando (puedes hacer clic y escribir) mientras está ampliada.
    /// Ctrl+↑ / Ctrl+↓ cambian el nivel; el mismo atajo otra vez sale.
    /// </summary>
    private void ToggleLiveZoom()
    {
        if (_live.IsActive)
        {
            _live.Stop();
            return;
        }
        if (_zoom != null) return; // no mezclar con el zoom estático

        if (!_live.Start(_settings.LiveZoomLevel))
        {
            _vm.ShowInfo("⚠ No se pudo iniciar el zoom en vivo.");
            Log.Write("No se pudo iniciar el zoom en vivo");
            return;
        }
        RegisterLiveZoomKeys();
    }

    private void RegisterLiveZoomKeys()
    {
        if (_hotkeys is null || _hotkeysSuspended) return;
        _liveUpId = _hotkeys.RegisterWithId(Native.MOD_CONTROL, VK_UP, () => _live.ZoomBy(LiveZoom.Step), repeat: true);
        _liveDownId = _hotkeys.RegisterWithId(Native.MOD_CONTROL, VK_DOWN, () => _live.ZoomBy(1 / LiveZoom.Step), repeat: true);
    }

    /// <summary>Zoom estático: congela la pantalla donde está el mouse y la amplía. Otra vez el atajo (o Esc) sale.</summary>
    private async void ToggleZoom()
    {
        if (_zoom != null) { _zoom.Exit(); return; }
        if (_zoomStarting || _live.IsActive) return;
        _zoomStarting = true;
        try
        {
            _focusBeforeZoom = Native.GetForegroundWindow();
            var bounds = ScreenCapture.MonitorUnderCursor();

            // Ocultar el panel un instante para que no quede "congelado" dentro de la captura.
            _window.Opacity = 0;
            _ripple?.HideNow();
            await Task.Delay(60);
            var image = ScreenCapture.Capture(bounds);
            _window.Opacity = 1;

            var zoom = new ZoomWindow(image, bounds, _settings.ZoomLevel, _settings.ZoomSmooth);
            zoom.ContentRendered += (_, _) =>
            {
                // El panel de teclas y el círculo del clic deben verse encima del zoom.
                Native.BringToTop(_window.Handle);
                Native.BringToTop(_ripple?.Handle ?? IntPtr.Zero);
            };
            zoom.Closed += (_, _) =>
            {
                _settings.ZoomLevel = zoom.ChosenLevel;
                _settings.Save();
                _zoom = null;
                if (_focusBeforeZoom != IntPtr.Zero) Native.SetForegroundWindow(_focusBeforeZoom);
            };
            _zoom = zoom;
            zoom.Show();
        }
        catch (Exception ex)
        {
            Log.Write("Error en zoom: " + ex);
            _window.Opacity = 1;
            _vm.ShowInfo("⚠ No se pudo hacer zoom: " + ex.Message);
        }
        finally
        {
            _zoomStarting = false;
        }
    }

    // ---------------- Entrada ----------------

    private bool IsAppHotkey(Combo combo) =>
        _settings.HotkeyZoom.Matches(combo) || _settings.HotkeyLiveZoom.Matches(combo)
        || _settings.HotkeyMovePanel.Matches(combo) || _settings.HotkeyPause.Matches(combo);

    private void OnCombo(Combo combo)
    {
        // Atajos que no se pudieron registrar en Windows: ejecutarlos desde aquí.
        foreach (var (key, action) in _fallbackHotkeys)
        {
            if (key.Matches(combo))
            {
                action();
                return;
            }
        }

        // Salida de emergencia: Esc tres veces seguidas (en menos de 1,5 s) cierra cualquier zoom.
        if (combo.Is(VK_ESCAPE) && (_live.IsActive || _zoom != null))
        {
            var now = DateTime.UtcNow;
            _escPresses.Enqueue(now);
            while (_escPresses.Count > 0 && now - _escPresses.Peek() > TimeSpan.FromSeconds(1.5)) _escPresses.Dequeue();
            if (_escPresses.Count >= 3)
            {
                _escPresses.Clear();
                _live.Stop();
                _zoom?.Exit();
                _vm.ShowInfo("Zoom cerrado (Esc ×3)");
            }
        }

        if (_paused) return;
        // Los atajos de la propia app no se muestran en el panel.
        if (IsAppHotkey(combo)) return;
        if (_live.IsActive && (combo.Is(VK_UP, Modifier.Ctrl) || combo.Is(VK_DOWN, Modifier.Ctrl))) return;
        if (_window.IsEditMode && combo.Is(VK_ESCAPE))
        {
            _window.SetEditMode(false);
            return;
        }
        _vm.ShowCombo(combo);
    }

    private void OnMouse(MouseHook.MouseEvent ev)
    {
        // El mouse fijo siempre refleja el estado real (si se pausa, se apaga).
        if (!_paused || !ev.IsDown) _vm.SetLiveMouse(ev.Action, ev.IsDown);

        if (!ev.IsDown)
        {
            _vm.ReleaseMouse(ev.Action);
            return;
        }
        // En modo mover, los clics sirven para arrastrar el panel: no mostrarlos.
        if (_paused || _window.IsEditMode) return;

        if (_settings.ShowClickRipple && !MouseHook.IsWheel(ev.Action))
        {
            // En el zoom en vivo el círculo va donde se VE el cursor (en la imagen ampliada).
            var (vx, vy) = _live.ToVisible(ev.X, ev.Y);
            _ripple?.Play(vx, vy, ThemeManager.MouseColor(_settings, ev.Action));
        }
        if (_settings.ShowMouse)
            _tracker.HandleMouse(ev.Action);
    }

    // ---------------- Bandeja del sistema ----------------

    private void CreateTray()
    {
        _menuZoom = new Forms.ToolStripMenuItem("Zoom", null, (_, _) => ToggleZoom());
        _menuLive = new Forms.ToolStripMenuItem("Zoom en vivo", null, (_, _) => ToggleLiveZoom());
        _menuMove = new Forms.ToolStripMenuItem("Mover panel", null, (_, _) => StartMovePanel());
        _menuVertical = new Forms.ToolStripMenuItem("Disposición vertical", null, (_, _) => _window.SetVertical(!_settings.Vertical));
        _menuPause = new Forms.ToolStripMenuItem("Pausar captura", null, (_, _) => Paused = !Paused);
        _menuMouse = new Forms.ToolStripMenuItem("Mostrar clics y scroll", null, (_, _) =>
        {
            _settings.ShowMouse = !_settings.ShowMouse;
            ApplySettings();
        });
        _menuRipple = new Forms.ToolStripMenuItem("Círculo donde hago clic", null, (_, _) =>
        {
            _settings.ShowClickRipple = !_settings.ShowClickRipple;
            ApplySettings();
        });

        var menu = new Forms.ContextMenuStrip();
        var settingsItem = new Forms.ToolStripMenuItem("Ajustes…", null, (_, _) => OpenSettings());
        settingsItem.Font = new Drawing.Font(settingsItem.Font, Drawing.FontStyle.Bold);
        menu.Items.Add(settingsItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(_menuZoom);
        menu.Items.Add(_menuLive);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(_menuMove);
        menu.Items.Add(_menuVertical);
        menu.Items.Add(_menuMouse);
        menu.Items.Add(_menuRipple);
        menu.Items.Add(_menuPause);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(new Forms.ToolStripMenuItem("Salir", null, (_, _) => Shutdown()));

        _tray = new Forms.NotifyIcon
        {
            Icon = CreateTrayIcon(),
            Text = "MouseKast",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _tray.DoubleClick += (_, _) => OpenSettings();
        SyncTray();
    }

    private void SyncTray()
    {
        if (_tray is null) return;
        _menuZoom!.Text = $"Zoom\t{_settings.HotkeyZoom}";
        _menuLive!.Text = $"Zoom en vivo\t{_settings.HotkeyLiveZoom}";
        _menuMove!.Text = $"Mover panel\t{_settings.HotkeyMovePanel}";
        _menuPause!.Text = $"Pausar captura\t{_settings.HotkeyPause}";
        _menuMove.Checked = _window.IsEditMode;
        _menuVertical!.Checked = _settings.Vertical;
        _menuPause.Checked = _paused;
        _menuMouse!.Checked = _settings.ShowMouse;
        _menuRipple!.Checked = _settings.ShowClickRipple;
        _tray.Text = _paused ? "MouseKast (en pausa)" : "MouseKast";
    }

    /// <summary>Ícono simple dibujado en código: una tecla con la letra K.</summary>
    private static Drawing.Icon CreateTrayIcon()
    {
        using var bmp = new Drawing.Bitmap(32, 32);
        using (var g = Drawing.Graphics.FromImage(bmp))
        {
            g.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.TextRenderingHint = Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            using var key = new Drawing.SolidBrush(Drawing.Color.FromArgb(255, 58, 61, 68));
            using var edge = new Drawing.Pen(Drawing.Color.FromArgb(255, 255, 194, 71), 2);
            g.FillRectangle(key, 2, 2, 28, 28);
            g.DrawRectangle(edge, 2, 2, 27, 27);
            using var font = new Drawing.Font("Segoe UI", 15, Drawing.FontStyle.Bold, Drawing.GraphicsUnit.Pixel);
            var size = g.MeasureString("K", font);
            g.DrawString("K", font, Drawing.Brushes.White, (32 - size.Width) / 2, (32 - size.Height) / 2);
        }
        return Drawing.Icon.FromHandle(bmp.GetHicon());
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _timer?.Stop();
        _hook?.Dispose();
        _mouseHook?.Dispose();
        _hotkeys?.Dispose();
        _live.Dispose(); // siempre devolver la pantalla a tamaño normal
        _settings?.Save();
        if (_tray != null)
        {
            _tray.Visible = false;
            _tray.Dispose();
        }
        _singleInstance?.Dispose();
        base.OnExit(e);
    }
}
