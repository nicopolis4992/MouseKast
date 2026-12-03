using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MouseKast.Input;

namespace MouseKast.Zoom;

/// <summary>
/// Zoom en vivo estilo ZoomIt (Ctrl+4).
///
/// Partes:
/// - Lupa "en vivo" (control Magnifier de Windows) a pantalla completa y transparente a los clics. Muestra la
///   pantalla ampliada EXCEPTO nuestras ventanas (panel, círculo del clic, cursor), que se ven encima, nítidas.
/// - Lupa "foto" invisible a escala 1: sirve para sacar una foto de la pantalla sin nuestras ventanas.
/// - Ventana de animación: cuando el nivel cambia (entrar, salir, Ctrl+rueda) la foto se amplía con la
///   tarjeta gráfica, suave y a la velocidad del monitor. Cambiar la escala de la lupa en vivo es lento
///   (20–50 ms por cuadro), por eso la lupa en vivo solo se usa cuando el nivel está quieto.
///
/// Cámara: queda quieta mientras el cursor se mueve por el centro y solo se desplaza cuando el cursor
/// empuja el borde de la vista; en las orillas de la pantalla no se mueve. El puntero real de Windows queda
/// sobre el contenido real (por eso los clics funcionan); se oculta y se dibuja un cursor propio en el lugar
/// correspondiente de la imagen ampliada.
/// Funciona sobre el monitor principal.
/// </summary>
public sealed class LiveZoom : IDisposable
{
    // ---------- Magnification API ----------
    [StructLayout(LayoutKind.Sequential)]
    private struct MAGTRANSFORM
    {
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 9)]
        public float[] v;
    }

    [DllImport("Magnification.dll")] private static extern bool MagInitialize();
    [DllImport("Magnification.dll")] private static extern bool MagUninitialize();
    [DllImport("Magnification.dll")] private static extern bool MagSetWindowSource(IntPtr hwnd, Native.RECT rect);
    [DllImport("Magnification.dll")] private static extern bool MagSetWindowTransform(IntPtr hwnd, ref MAGTRANSFORM t);
    [DllImport("Magnification.dll")] private static extern bool MagSetWindowFilterList(IntPtr hwnd, int mode, int count, IntPtr[] list);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(int exStyle, string className, string windowName, int style,
        int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int cmd);
    [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEX
    {
        public int cbSize;
        public int style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra, cbWndExtra;
        public IntPtr hInstance, hIcon, hCursor, hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassEx(ref WNDCLASSEX wc);
    [DllImport("kernel32.dll", CharSet = CharSet.Ansi)]
    private static extern IntPtr GetProcAddress(IntPtr module, string name);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadLibrary(string name);

    private const string HostClass = "MouseKastLiveZoomHost";
    private static bool _classRegistered;

    /// <summary>
    /// Registra una clase de ventana simple que usa directamente DefWindowProc de Windows.
    /// (No usamos una ventana WPF porque WPF le quita WS_EX_LAYERED y entonces los clics no la atraviesan.)
    /// </summary>
    private static void EnsureHostClass()
    {
        if (_classRegistered) return;
        var wc = new WNDCLASSEX
        {
            cbSize = Marshal.SizeOf<WNDCLASSEX>(),
            lpfnWndProc = GetProcAddress(LoadLibrary("user32.dll"), "DefWindowProcW"),
            hInstance = Native.GetModuleHandle(null),
            lpszClassName = HostClass,
        };
        if (RegisterClassEx(ref wc) == 0)
            Log.Write("RegisterClassEx falló: " + Marshal.GetLastWin32Error());
        _classRegistered = true;
    }

    private const int WS_POPUP = unchecked((int)0x80000000);
    private const int WS_CHILD = 0x40000000;
    private const int WS_VISIBLE = 0x10000000;
    private const int WS_CLIPCHILDREN = 0x02000000;
    private const int WS_EX_TOPMOST = 0x00000008;
    private const int MW_FILTERMODE_EXCLUDE = 0;

    public const double MinLevel = 1.25;
    public const double MaxLevel = 8.0;
    public const double Step = 1.25;

    /// <summary>Duración de cada animación de zoom (entrar, salir o cambiar de nivel).</summary>
    private const double AnimSeconds = 0.32;

    /// <summary>Franja junto a cada borde de la vista (fracción de la pantalla) donde el cursor empuja la cámara.</summary>
    private const double EdgeBand = 0.12;

    private bool _initialized;
    private bool _active;
    private bool _exiting;
    private System.Drawing.Rectangle _screen;
    private ZoomCursor? _cursor;
    private ZoomFrameWindow? _frame;

    private IntPtr _liveHost, _liveMag;   // lupa en vivo (visible cuando el nivel está quieto)
    private IntPtr _snapHost, _snapMag;   // lupa invisible a escala 1, para sacar fotos
    private double _magScale;             // escala aplicada a la lupa en vivo
    private bool _liveVisible;

    // Animación del nivel: de _animFrom a _target en AnimSeconds, con aceleración y frenado suaves.
    private double _current = 1;
    private double _target = 2;
    private double _animFrom = 1;
    private double _animT = 1;
    private bool Animating => _animT < 1;
    private int _framePending;   // cuadros que faltan para que la foto esté dibujada
    // Cuadros que la foto sigue encima después de mostrar la lupa en vivo debajo. La lupa tarda en dibujar
    // la nueva escala; si se quitara la foto enseguida se vería un cuadro viejo (otra app o la de atrás).
    private int _handoff;
    private const int HandoffFrames = 3;
    private TimeSpan _lastFrame;

    // Cámara (relativa al monitor, en píxeles reales con decimales): esquina superior izquierda de lo que se ve.
    private double _camX, _camY;
    private double _viewX, _viewY;
    private double _scale = 1;

    public bool IsActive => _active;

    /// <summary>Último nivel elegido (para recordarlo la próxima vez).</summary>
    public double ChosenLevel { get; private set; } = 2;

    /// <summary>Se llama al crear la lupa: debe devolver las ventanas propias que NO se amplían.</summary>
    public Func<IntPtr[]>? GetExcludedWindows { get; set; }

    /// <summary>Después de mostrar la lupa o la animación (para volver a poner el panel encima).</summary>
    public event Action? Started;

    /// <summary>Cuando cambia el nivel elegido (para guardarlo).</summary>
    public event Action? LevelChanged;

    /// <summary>Cuando terminó de salir.</summary>
    public event Action? Ended;

    private static void Dbg(string m) { if (Environment.GetEnvironmentVariable("KEYVIZ_DEBUG") == "1") Log.Write(m); }

    public bool Start(double level)
    {
        if (_active) return true;
        Dbg("Start");
        if (!_initialized)
        {
            _initialized = MagInitialize();
            if (!_initialized) return false;
        }
        if (_cursor == null)
        {
            _cursor = new ZoomCursor();
            _cursor.Show();
        }
        if (_frame == null)
        {
            _frame = new ZoomFrameWindow();
            _frame.Show();
        }
        // Las lupas se crean una sola vez (crearlas tarda) y luego solo se muestran u ocultan.
        if (_liveHost == IntPtr.Zero && !CreateWindows()) return false;
        _screen = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
        SetLiveVisible(false);
        ShowWindow(_snapHost, 4 /* SW_SHOWNOACTIVATE */);
        ShowWindow(_liveHost, 4 /* SW_SHOWNOACTIVATE */);

        Native.GetCursorPos(out var pt);
        _camX = _camY = 0;
        _scale = _current = 1;
        _viewX = pt.X - _screen.X;
        _viewY = pt.Y - _screen.Y;
        _exiting = false;
        _active = true;
        _lastFrame = TimeSpan.Zero;

        ChosenLevel = Math.Clamp(level, MinLevel, MaxLevel);
        if (!BeginAnimation(ChosenLevel))
        {
            Finish();
            return false;
        }
        _cursor.HideSystemCursor();
        UpdateView();
        CompositionTarget.Rendering += OnRendering;
        return true;
    }

    private bool CreateWindows()
    {
        _screen = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
        EnsureHostClass();
        var inst = Native.GetModuleHandle(null);
        // Siempre encima, transparentes a los clics y sin tomar el foco
        // (WS_EX_LAYERED + WS_EX_TRANSPARENT es lo que hace que los clics las atraviesen).
        int ex = WS_EX_TOPMOST | Native.WS_EX_LAYERED | Native.WS_EX_TRANSPARENT | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE;

        _snapHost = CreateWindowEx(ex, HostClass, "MouseKastLiveZoomSnapshot", WS_POPUP | WS_CLIPCHILDREN,
            _screen.X, _screen.Y, _screen.Width, _screen.Height, IntPtr.Zero, IntPtr.Zero, inst, IntPtr.Zero);
        _liveHost = CreateWindowEx(ex, HostClass, "MouseKastLiveZoom", WS_POPUP | WS_CLIPCHILDREN,
            _screen.X, _screen.Y, _screen.Width, _screen.Height, IntPtr.Zero, IntPtr.Zero, inst, IntPtr.Zero);
        if (_snapHost == IntPtr.Zero || _liveHost == IntPtr.Zero)
        {
            Log.Write("No se pudo crear la ventana de la lupa: " + Marshal.GetLastWin32Error());
            DestroyWindows();
            return false;
        }
        // Las dos empiezan invisibles (transparencia 0).
        SetLayeredWindowAttributes(_snapHost, 0, 0, 0x2 /* LWA_ALPHA */);
        SetLayeredWindowAttributes(_liveHost, 0, 0, 0x2 /* LWA_ALPHA */);
        _liveVisible = false;

        _snapMag = CreateWindowEx(0, "Magnifier", "MouseKastSnapshotMagnifier", WS_CHILD | WS_VISIBLE,
            0, 0, _screen.Width, _screen.Height, _snapHost, IntPtr.Zero, inst, IntPtr.Zero);
        _liveMag = CreateWindowEx(0, "Magnifier", "MouseKastMagnifier", WS_CHILD | WS_VISIBLE,
            0, 0, _screen.Width, _screen.Height, _liveHost, IntPtr.Zero, inst, IntPtr.Zero);
        if (_snapMag == IntPtr.Zero || _liveMag == IntPtr.Zero)
        {
            Log.Write("No se pudo crear la ventana Magnifier: " + Marshal.GetLastWin32Error());
            DestroyWindows();
            return false;
        }

        // Ninguna de las dos copia nuestras propias ventanas.
        var excluded = (GetExcludedWindows?.Invoke() ?? [])
            .Append(_cursor?.Handle ?? IntPtr.Zero).Append(_frame?.Handle ?? IntPtr.Zero)
            .Append(_liveHost).Append(_snapHost)
            .Where(h => h != IntPtr.Zero).ToArray();
        if (!MagSetWindowFilterList(_snapMag, MW_FILTERMODE_EXCLUDE, excluded.Length, excluded) ||
            !MagSetWindowFilterList(_liveMag, MW_FILTERMODE_EXCLUDE, excluded.Length, excluded))
            Log.Write("MagSetWindowFilterList falló");

        var one = new MAGTRANSFORM { v = [1, 0, 0, 0, 1, 0, 0, 0, 1] };
        MagSetWindowTransform(_snapMag, ref one);
        _magScale = 0;

        return true;
    }

    /// <summary>Oculta las lupas sin destruirlas (para la próxima vez).</summary>
    private void HideWindows()
    {
        SetLiveVisible(false);
        if (_liveHost != IntPtr.Zero) ShowWindow(_liveHost, 0 /* SW_HIDE */);
        if (_snapHost != IntPtr.Zero) ShowWindow(_snapHost, 0 /* SW_HIDE */);
    }

    private void DestroyWindows()
    {
        // Primero hacerlas invisibles y después destruirlas (así no queda ningún cuadro blanco).
        foreach (var h in new[] { _liveHost, _snapHost })
        {
            if (h == IntPtr.Zero) continue;
            SetLayeredWindowAttributes(h, 0, 0, 0x2 /* LWA_ALPHA */);
            ShowWindow(h, 0 /* SW_HIDE */);
            DestroyWindow(h); // destruye también su lupa (ventana hija)
        }
        _liveHost = _snapHost = _liveMag = _snapMag = IntPtr.Zero;
        _liveVisible = false;
    }

    /// <summary>Foto de la pantalla a tamaño real, sin nuestras ventanas (unos 35 ms).</summary>
    private BitmapSource? Snapshot()
    {
        if (_snapMag == IntPtr.Zero) return null;
        try
        {
            MagSetWindowSource(_snapMag, new Native.RECT
            {
                Left = _screen.X, Top = _screen.Y, Right = _screen.X + _screen.Width, Bottom = _screen.Y + _screen.Height,
            });
            using var bmp = new System.Drawing.Bitmap(_screen.Width, _screen.Height, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
            using (var g = System.Drawing.Graphics.FromImage(bmp))
            {
                var dc = g.GetHdc();
                try { PrintWindow(_snapMag, dc, 2 /* PW_RENDERFULLCONTENT */); }
                finally { g.ReleaseHdc(dc); }
            }
            var data = bmp.LockBits(new System.Drawing.Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, bmp.PixelFormat);
            try
            {
                var src = BitmapSource.Create(bmp.Width, bmp.Height, 96, 96, PixelFormats.Bgr32, null,
                    data.Scan0, data.Stride * bmp.Height, data.Stride);
                src.Freeze();
                return src;
            }
            finally { bmp.UnlockBits(data); }
        }
        catch (Exception ex)
        {
            Log.Write("No se pudo tomar la foto para el zoom: " + ex.Message);
            return null;
        }
    }

    /// <summary>
    /// Empieza una animación hacia "level". Si la lupa en vivo estaba a la vista, primero se saca una foto
    /// y se pone la ventana de animación encima en el mismo encuadre (el cambio no se nota).
    /// </summary>
    private bool BeginAnimation(double level)
    {
        if (_frame == null) return false;
        if (!_frame.IsOnScreen && _framePending == 0)
        {
            Dbg("snapshot...");
            var photo = Snapshot();
            Dbg("snapshot listo");
            if (photo == null) return false;
            _frame.SetImage(photo, _screen);
            _frame.SetView(_scale, _camX, _camY);
            // WPF dibuja la foto en el próximo cuadro; la ventana se trae a la pantalla después de eso
            // (si se trajera antes se vería un cuadro vacío).
            _framePending = 4;
        }
        else if (_handoff > 0)
        {
            // Se pidió otro nivel mientras la lupa en vivo se preparaba debajo de la foto: seguir con la foto.
            _handoff = 0;
            SetLiveVisible(false);
        }
        _animFrom = _current;
        _target = level;
        _animT = 0;
        return true;
    }

    private void SetLiveVisible(bool visible)
    {
        if (_liveHost == IntPtr.Zero || _liveVisible == visible) return;
        SetLayeredWindowAttributes(_liveHost, 0, (byte)(visible ? 255 : 0), 0x2 /* LWA_ALPHA */);
        _liveVisible = visible;
    }

    public void ZoomBy(double factor)
    {
        if (!_active || _exiting) return;
        ChosenLevel = Math.Clamp(ChosenLevel * factor, MinLevel, MaxLevel);
        BeginAnimation(ChosenLevel);
        LevelChanged?.Invoke();
    }

    public void Stop()
    {
        if (!_active || _exiting) return;
        _exiting = true;
        if (!BeginAnimation(1)) Finish();
    }

    /// <summary>
    /// Convierte un punto real de la pantalla al lugar donde se ve dentro del zoom
    /// (para dibujar el círculo del clic donde se ve el cursor).
    /// </summary>
    public (int X, int Y) ToVisible(int x, int y)
    {
        if (!_active) return (x, y);
        return (_screen.X + (int)Math.Round((x - _screen.X + 0.5 - _camX) * _scale),
                _screen.Y + (int)Math.Round((y - _screen.Y + 0.5 - _camY) * _scale));
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (now == _lastFrame) return;
        double dt = _lastFrame == TimeSpan.Zero ? 1 / 60.0 : Math.Min(0.05, (now - _lastFrame).TotalSeconds);
        _lastFrame = now;

        if (_framePending > 0)
        {
            // Esperando a que la foto esté dibujada; mientras tanto se ve la lupa en vivo (o la pantalla).
            if (--_framePending > 0) return;
            _frame!.SetView(_scale, _camX, _camY);
            _frame.MoveOnScreen();
            SetLiveVisible(false);
            Started?.Invoke();
            if (_cursor != null) Native.BringToTop(_cursor.Handle);
            dt = 0;
            Dbg("foto en pantalla");
        }

        if (Animating)
        {
            _animT = Math.Min(1, _animT + dt / AnimSeconds);
            // Curva suave (acelera y frena) aplicada en escala logarítmica: cada paso de zoom se siente igual.
            double t = _animT;
            double ease = t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;
            _current = Math.Exp(Math.Log(_animFrom) + (Math.Log(_target) - Math.Log(_animFrom)) * ease);

            if (!Animating && _exiting)
            {
                Finish();
                return;
            }
        }
        UpdateView();

        // Terminó la animación: la lupa en vivo toma el lugar de la foto. Primero se muestra DEBAJO de la foto
        // y se le dan unos cuadros para dibujar; recién entonces se quita la foto (sin cuadros viejos a la vista).
        if (!Animating && _frame is { IsOnScreen: true })
        {
            if (_handoff == 0)
            {
                ApplyLive();
                SetLiveVisible(true);
                Native.BringToTop(_liveHost);
                Native.BringToTop(_frame.Handle);
                Started?.Invoke();
                if (_cursor != null) Native.BringToTop(_cursor.Handle);
                _handoff = HandoffFrames;
            }
            else if (--_handoff == 0)
            {
                Native.BringToTop(_liveHost);
                Started?.Invoke();
                if (_cursor != null) Native.BringToTop(_cursor.Handle);
                _frame.Park();
            }
        }
    }

    /// <summary>Calcula la cámara y actualiza lo que se ve (foto animada o lupa en vivo) y el cursor dibujado.</summary>
    private void UpdateView()
    {
        Native.GetCursorPos(out var pt);
        double rx = Math.Clamp(pt.X - _screen.X, 0, _screen.Width - 1) + 0.5;
        double ry = Math.Clamp(pt.Y - _screen.Y, 0, _screen.Height - 1) + 0.5;
        double s = _current;
        int W = _screen.Width, H = _screen.Height;

        if (s != _scale)
        {
            // Mientras cambia el nivel, lo que se ve bajo el cursor se queda bajo el cursor.
            _camX = rx - _viewX / s;
            _camY = ry - _viewY / s;
        }
        else
        {
            _camX = Follow(_camX, rx, s, W);
            _camY = Follow(_camY, ry, s, H);
        }
        _camX = Math.Clamp(_camX, 0, W - W / s);
        _camY = Math.Clamp(_camY, 0, H - H / s);
        if (!Animating)
        {
            // Nivel quieto: cámara en píxeles enteros, igual que la lupa en vivo.
            _camX = Math.Clamp(Math.Round(_camX), 0, Math.Floor(W - W / s));
            _camY = Math.Clamp(Math.Round(_camY), 0, Math.Floor(H - H / s));
        }
        _scale = s;

        if (_frame is { IsOnScreen: true })
        {
            _frame.SetView(s, _camX, _camY);
            if (_handoff > 0) ApplyLive(); // la lupa de debajo sigue el mismo encuadre
        }
        else ApplyLive();

        // Dónde se ve el puntero dentro de la imagen ampliada.
        _viewX = Math.Clamp((rx - _camX) * s, 0, W - 1);
        _viewY = Math.Clamp((ry - _camY) * s, 0, H - 1);
        _cursor?.MoveTo(_screen.X + (int)Math.Round(_viewX), _screen.Y + (int)Math.Round(_viewY), s);
        if (Environment.GetEnvironmentVariable("KEYVIZ_DEBUG") == "1")
            Log.Write($"s={s:0.000} r=({rx},{ry}) cam=({_camX:0.0},{_camY:0.0}) view=({_viewX:0},{_viewY:0}) frame={_frame?.IsOnScreen} anim={_animT:0.00}");
    }

    /// <summary>
    /// Lleva el encuadre actual a la lupa en vivo. Con el nivel quieto la cámara está en píxeles enteros
    /// (la lupa solo acepta una zona de origen entera), así coincide exactamente con la foto animada.
    /// </summary>
    private void ApplyLive()
    {
        if (_liveMag == IntPtr.Zero) return;
        double s = _scale;
        int W = _screen.Width, H = _screen.Height;
        int sw = Math.Min(W, (int)Math.Ceiling(W / s));
        int sh = Math.Min(H, (int)Math.Ceiling(H / s));
        int x0 = Math.Clamp((int)Math.Round(_camX), 0, W - sw);
        int y0 = Math.Clamp((int)Math.Round(_camY), 0, H - sh);

        if (s != _magScale)
        {
            // Cambiar la escala de la lupa es lento: solo se hace al terminar una animación.
            var t = new MAGTRANSFORM { v = [(float)s, 0, 0, 0, (float)s, 0, 0, 0, 1] };
            MagSetWindowTransform(_liveMag, ref t);
            _magScale = s;
        }
        // Además de fijar la zona, hace que la lupa se redibuje (así se ve "en vivo").
        MagSetWindowSource(_liveMag, new Native.RECT
        {
            Left = _screen.X + x0, Top = _screen.Y + y0,
            Right = _screen.X + x0 + sw, Bottom = _screen.Y + y0 + sh,
        });
    }

    /// <summary>
    /// Mueve la cámara en un eje solo si el cursor entró en la franja del borde de la vista.
    /// En las orillas de la pantalla la cámara ya no puede moverse más y el cursor llega hasta la esquina.
    /// </summary>
    private static double Follow(double cam, double real, double scale, int screen)
    {
        double band = screen * EdgeBand;
        double view = (real - cam) * scale;           // dónde se vería el cursor con la cámara actual
        if (view < band) cam = real - band / scale;
        else if (view > screen - band) cam = real - (screen - band) / scale;
        return cam;
    }

    private void Finish()
    {
        CompositionTarget.Rendering -= OnRendering;
        // La foto a escala 1 es igual a la pantalla real: se quita después de ocultar las lupas.
        HideWindows();
        _cursor?.RestoreSystemCursor();
        _cursor?.HideNow();
        _frame?.Park();
        _active = false;
        _exiting = false;
        _animT = 1;
        _framePending = 0;
        _handoff = 0;
        _camX = _camY = 0; _scale = _current = 1;
        Ended?.Invoke();
    }

    public void Dispose()
    {
        if (_active)
        {
            CompositionTarget.Rendering -= OnRendering;
            _frame?.Park();
            _active = false;
        }
        DestroyWindows();
        _cursor?.RestoreSystemCursor();
        if (_initialized)
        {
            MagUninitialize();
            _initialized = false;
        }
    }
}
