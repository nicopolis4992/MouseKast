using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using MouseKast.Input;
using MouseKast.Overlay;
using System.Windows.Controls.Primitives;
using Shapes = System.Windows.Shapes;
using MouseAction = MouseKast.Input.MouseAction;

namespace MouseKast.Settings;

/// <summary>
/// Ventana de ajustes: menú lateral, vista previa en vivo arriba y tarjetas con opciones.
/// Todo se aplica al instante (y se guarda solo).
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly ISettingsHost _host;
    private AppSettings S => _host.Settings;
    private readonly List<(string Icon, string Title, Func<UIElement> Build)> _pages;

    private static readonly string[] KeyPalette = ["#3A3D44", "#1F1F1F", "#F2F2F2", "#2D4A7A", "#4B2D6B", "#1E5E4A", "#7A2D2D", "#8A6A1E"];
    private static readonly string[] TextPalette = ["#FFFFFF", "#111111", "#FFC247", "#4FC3F7", "#81C784", "#FF8A65"];
    private static readonly string[] PanelPalette = ["#181A1F", "#000000", "#FFFFFF", "#1B2433", "#2A1B33", "#3A3A3A"];
    private static readonly string[] AccentPalette = ["#FFC247", "#4FC3F7", "#81C784", "#FF8A65", "#E57373", "#BA68C8", "#FFFFFF"];

    public SettingsWindow(ISettingsHost host)
    {
        _host = host;
        InitializeComponent();
        SourceInitialized += (_, _) => UseDarkTitleBar();

        _pages =
        [
            ("", "General", BuildGeneral),
            ("", "Estilo", BuildStyle),
            ("", "Posición", BuildPosition),
            ("", "Mouse", BuildMouse),
            ("", "Zoom", BuildZoom),
            ("", "Atajos", BuildHotkeys),
            ("", "Acerca de", BuildAbout),
        ];

        foreach (var (icon, title, _) in _pages)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new TextBlock
            {
                Text = icon,
                FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize = 16,
                Width = 28,
                VerticalAlignment = VerticalAlignment.Center,
            });
            row.Children.Add(new TextBlock { Text = title, FontSize = 15, VerticalAlignment = VerticalAlignment.Center });
            NavList.Items.Add(new ListBoxItem { Content = row });
        }
        NavList.SelectionChanged += (_, _) => ShowPage(NavList.SelectedIndex);
        NavList.SelectedIndex = 0;

        BuildPreview();
        Closed += (_, _) => _host.SuspendHotkeys(false); // por si se cerró grabando un atajo
    }

    public void SelectPage(int index) => NavList.SelectedIndex = Math.Clamp(index, 0, _pages.Count - 1);

    // ---------------- Vista previa ----------------

    private void BuildPreview()
    {
        var keys = EntryViewModel.Sequence("A");
        keys.AppendKey("S");
        keys.AppendKey("D");
        var save = EntryViewModel.FromCombo(new Combo([Modifier.Ctrl], 0x53, "S"));
        save.Count = 2;

        PreviewList.ItemsSource = new List<EntryViewModel>
        {
            EntryViewModel.FromCombo(new Combo([], null, null, MouseAction.Left)),
            keys,
            save,
            EntryViewModel.FromCombo(new Combo([Modifier.Shift], null, null, MouseAction.Middle)),
            EntryViewModel.FromCombo(new Combo([Modifier.Ctrl], null, null, MouseAction.WheelUp)),
        };
    }

    // ---------------- Páginas ----------------

    private void ShowPage(int index)
    {
        if (index < 0) return;
        PageHost.Children.Clear();
        PageHost.Children.Add(_pages[index].Build());
    }

    private UIElement BuildGeneral()
    {
        var p = Page("General", "Opciones básicas de MouseKast.");
        p.Children.Add(Card("Iniciar con Windows", "Abre MouseKast automáticamente al encender el computador.",
            Switch(StartupHelper.IsEnabled, v =>
            {
                try { StartupHelper.Set(v); }
                catch (Exception ex) { MessageBox.Show(this, "No se pudo cambiar: " + ex.Message, "MouseKast"); }
            })));
        p.Children.Add(Card("Pausar captura",
            $"Deja de mostrar teclas y clics (por ejemplo al escribir una contraseña). Atajo: {S.HotkeyPause}.",
            Switch(_host.Paused, v => _host.Paused = v)));
        p.Children.Add(Card("Juntar letras escritas",
            "Muestra lo que escribes como una palabra (\"hola\") en vez de teclas separadas. " +
            "Déjalo apagado para atajos de una tecla, como en Blender.",
            Switch(S.JoinTypedText, v => { S.JoinTypedText = v; _host.ApplySettings(); })));
        return p;
    }

    private UIElement BuildStyle()
    {
        var p = Page("Estilo", "Colores y tamaño de las teclas. La vista previa de arriba cambia al instante.");
        p.Children.Add(Card("Tamaño", "Tamaño de las letras de las teclas.",
            SliderRow(14, 48, S.FontSize, 1, v => $"{v:0} px", v => { S.FontSize = v; _host.ApplySettings(); })));
        p.Children.Add(Card("Color de las teclas", null,
            ColorRow(S.KeyColor, KeyPalette, v => { S.KeyColor = v; _host.ApplySettings(); }), stacked: true));
        p.Children.Add(Card("Color del texto", null,
            ColorRow(S.KeyTextColor, TextPalette, v => { S.KeyTextColor = v; _host.ApplySettings(); }), stacked: true));
        p.Children.Add(Card("Color del fondo", "El recuadro que rodea cada combinación.",
            ColorRow(S.PanelColor, PanelPalette, v => { S.PanelColor = v; _host.ApplySettings(); }), stacked: true));
        p.Children.Add(Card("Opacidad del fondo", null,
            SliderRow(0, 1, S.PanelOpacity, 0.05, v => $"{v * 100:0} %", v => { S.PanelOpacity = v; _host.ApplySettings(); })));
        p.Children.Add(Card("Color de acento", "Contador (×3), avisos y botones laterales del mouse.",
            ColorRow(S.AccentColor, AccentPalette, v => { S.AccentColor = v; _host.ApplySettings(); }), stacked: true));
        p.Children.Add(Card("Redondeo de esquinas", null,
            SliderRow(0, 24, S.CornerRadius, 1, v => $"{v:0}", v => { S.CornerRadius = v; _host.ApplySettings(); })));
        return p;
    }

    private UIElement BuildPosition()
    {
        var p = Page("Posición", "Dónde aparece el panel y cuánto tiempo se ven las teclas.");

        var corners = new UniformGrid { Columns = 2, Width = 200, HorizontalAlignment = HorizontalAlignment.Right };
        corners.Children.Add(CornerButton("↖  Arriba izq.", false, false));
        corners.Children.Add(CornerButton("↗  Arriba der.", true, false));
        corners.Children.Add(CornerButton("↙  Abajo izq.", false, true));
        corners.Children.Add(CornerButton("↘  Abajo der.", true, true));
        p.Children.Add(Card("Esquina", "Lleva el panel a una esquina de la pantalla.", corners));

        p.Children.Add(Card("Margen", "Distancia desde el borde de la pantalla (para la esquina elegida).",
            SliderRow(0, 300, S.CornerMargin, 5, v => $"{v:0} px", v =>
            {
                S.CornerMargin = v;
                _host.SetCorner(S.AnchorRight, S.AnchorBottom);
            })));

        var move = DarkButton("Mover con el mouse", () => _host.StartMovePanel());
        p.Children.Add(Card("Posición libre",
            $"Arrastra el panel a cualquier lugar. Termina con Esc. Atajo: {S.HotkeyMovePanel}.", move));

        p.Children.Add(Card("Disposición vertical", "Cada combinación en su propia fila (apagado: una al lado de la otra).",
            Switch(S.Vertical, v => { S.Vertical = v; _host.ApplySettings(); })));
        p.Children.Add(Card("Duración", "Cuánto tiempo se ven las teclas antes de desaparecer.",
            SliderRow(0.5, 10, S.DisplaySeconds, 0.5, v => $"{v:0.0} s", v => { S.DisplaySeconds = v; _host.ApplySettings(); })));
        p.Children.Add(Card("Máximo de filas", "Cuántas combinaciones se ven al mismo tiempo.",
            SliderRow(1, 15, S.MaxEntries, 1, v => $"{v:0}", v => { S.MaxEntries = (int)v; _host.ApplySettings(); })));
        return p;
    }

    private UIElement BuildMouse()
    {
        var p = Page("Mouse", "El mouse dibujado arriba del panel y el círculo donde haces clic.");
        p.Children.Add(Card("Mostrar el mouse y los clics", "Mouse fijo arriba del panel y combinaciones como Ctrl + clic.",
            Switch(S.ShowMouse, v => { S.ShowMouse = v; _host.ApplySettings(); })));
        p.Children.Add(Card("Círculo donde hago clic", "Un círculo de color aparece en la pantalla en cada clic.",
            Switch(S.ShowClickRipple, v => { S.ShowClickRipple = v; _host.ApplySettings(); })));
        p.Children.Add(Card("Clic izquierdo", null,
            ColorRow(S.MouseLeftColor, AccentPalette, v => { S.MouseLeftColor = v; _host.ApplySettings(); }), stacked: true));
        p.Children.Add(Card("Clic derecho", null,
            ColorRow(S.MouseRightColor, AccentPalette, v => { S.MouseRightColor = v; _host.ApplySettings(); }), stacked: true));
        p.Children.Add(Card("Clic central y scroll", null,
            ColorRow(S.MouseMiddleColor, AccentPalette, v => { S.MouseMiddleColor = v; _host.ApplySettings(); }), stacked: true));
        return p;
    }

    private UIElement BuildZoom()
    {
        var p = Page("Zoom", "Ampliar la pantalla para mostrar ventanas u opciones pequeñas.");
        p.Children.Add(Card("Nivel inicial del zoom",
            $"Con {S.HotkeyZoom} la pantalla se congela y se amplía. La rueda cambia el nivel; Esc o clic derecho sale.",
            SliderRow(1.25, 8, S.ZoomLevel, 0.25, v => $"{v:0.00}×", v => { S.ZoomLevel = v; _host.ApplySettings(); })));
        p.Children.Add(Card("Nivel inicial del zoom en vivo",
            $"Con {S.HotkeyLiveZoom} puedes seguir trabajando ampliado. Ctrl+↑ / Ctrl+↓ cambian el nivel.",
            SliderRow(1.25, 8, S.LiveZoomLevel, 0.25, v => $"{v:0.00}×", v => { S.LiveZoomLevel = v; _host.ApplySettings(); })));
        p.Children.Add(Card("Imagen suavizada",
            "Zoom estático con bordes suaves (como ZoomIt). Apágalo para ver píxeles nítidos con mucho aumento.",
            Switch(S.ZoomSmooth, v => { S.ZoomSmooth = v; _host.ApplySettings(); })));
        return p;
    }

    private TextBlock? _hotkeyStatus;

    private UIElement BuildHotkeys()
    {
        var p = Page("Atajos", "Haz clic en un atajo y presiona la nueva combinación. Esc cancela.");
        _hotkeyStatus = new TextBlock { Foreground = Brushes.Salmon, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 0, 0, 12) };
        p.Children.Add(_hotkeyStatus);

        p.Children.Add(Card("Zoom", "Congela la pantalla y la amplía.",
            HotkeyButton(() => S.HotkeyZoom, h => S.HotkeyZoom = h)));
        p.Children.Add(Card("Zoom en vivo", "Amplía la pantalla mientras sigues trabajando.",
            HotkeyButton(() => S.HotkeyLiveZoom, h => S.HotkeyLiveZoom = h)));
        p.Children.Add(Card("Mover panel", "Activa el modo para arrastrar el panel.",
            HotkeyButton(() => S.HotkeyMovePanel, h => S.HotkeyMovePanel = h)));
        p.Children.Add(Card("Pausar captura", "Deja de mostrar teclas (útil para contraseñas).",
            HotkeyButton(() => S.HotkeyPause, h => S.HotkeyPause = h)));

        var reset = DarkButton("Restablecer atajos", () =>
        {
            var d = new AppSettings();
            S.HotkeyZoom = d.HotkeyZoom;
            S.HotkeyLiveZoom = d.HotkeyLiveZoom;
            S.HotkeyMovePanel = d.HotkeyMovePanel;
            S.HotkeyPause = d.HotkeyPause;
            ReportHotkeys(_host.ApplyHotkeys());
            _host.ApplySettings();
            ShowPage(NavList.SelectedIndex);
        });
        p.Children.Add(Card("Valores originales", "Ctrl+1, Ctrl+4, Ctrl+Alt+Shift+K y Ctrl+Alt+Shift+P.", reset));
        return p;
    }

    private UIElement BuildAbout()
    {
        var p = Page("Acerca de", "");
        var version = typeof(SettingsWindow).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
        p.Children.Add(Card($"MouseKast {version}",
            "Muestra en pantalla las teclas, combinaciones y clics que haces, y amplía la pantalla como ZoomIt. " +
            "Hecho para dar clases.", new TextBlock()));
        p.Children.Add(Card("Archivos",
            $"Ajustes: %AppData%\\MouseKast\\settings.json\nRegistro de errores: %TEMP%\\MouseKast.log", new TextBlock()));
        return p;
    }

    // ---------------- Piezas reutilizables ----------------

    private static StackPanel Page(string title, string subtitle)
    {
        var p = new StackPanel();
        p.Children.Add(new TextBlock { Text = title, FontSize = 26, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
        if (!string.IsNullOrEmpty(subtitle))
            p.Children.Add(new TextBlock
            {
                Text = subtitle,
                Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0x9A, 0xA4)),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 18),
            });
        return p;
    }

    /// <summary>Tarjeta: título y descripción a la izquierda, control a la derecha (o debajo si stacked).</summary>
    private static Border Card(string title, string? description, UIElement control, bool stacked = false)
    {
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeights.SemiBold });
        if (!string.IsNullOrEmpty(description))
            text.Children.Add(new TextBlock
            {
                Text = description,
                Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0x9A, 0xA4)),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 0),
            });

        var grid = new Grid();
        if (stacked)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(control, 1);
            if (control is FrameworkElement fe) fe.Margin = new Thickness(0, 12, 0, 0);
        }
        else
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(control, 1);
            if (control is FrameworkElement fe)
            {
                fe.Margin = new Thickness(24, 0, 0, 0);
                fe.VerticalAlignment = VerticalAlignment.Center;
            }
        }
        grid.Children.Add(text);
        grid.Children.Add(control);

        return new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0x27, 0x27, 0x2D)),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(20, 16, 20, 16),
            Margin = new Thickness(0, 0, 0, 10),
            Child = grid,
        };
    }

    private CheckBox Switch(bool value, Action<bool> changed)
    {
        var cb = new CheckBox { IsChecked = value, Style = (Style)FindResource("Switch") };
        cb.Checked += (_, _) => changed(true);
        cb.Unchecked += (_, _) => changed(false);
        return cb;
    }

    private Button DarkButton(string text, Action click)
    {
        var b = new Button { Content = text, Style = (Style)FindResource("DarkButton") };
        b.Click += (_, _) => click();
        return b;
    }

    private Button CornerButton(string text, bool right, bool bottom)
    {
        var b = DarkButton(text, () => _host.SetCorner(right, bottom));
        b.Margin = new Thickness(3);
        b.Padding = new Thickness(8, 6, 8, 6);
        return b;
    }

    private static StackPanel SliderRow(double min, double max, double value, double step,
        Func<double, string> format, Action<double> changed)
    {
        var label = new TextBlock { Text = format(value), Width = 64, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        var slider = new Slider
        {
            Minimum = min, Maximum = max, Value = Math.Clamp(value, min, max),
            Width = 240, TickFrequency = step, IsSnapToTickEnabled = true,
            VerticalAlignment = VerticalAlignment.Center,
        };
        slider.ValueChanged += (_, e) =>
        {
            label.Text = format(e.NewValue);
            changed(e.NewValue);
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(slider);
        row.Children.Add(label);
        return row;
    }

    /// <summary>Muestras de color para hacer clic + campo para escribir un color propio (#RRGGBB).</summary>
    private WrapPanel ColorRow(string current, string[] palette, Action<string> changed)
    {
        var row = new WrapPanel();
        var swatches = new List<(string Hex, Shapes.Ellipse Ring)>();
        var hexBox = new TextBox { Text = current, Width = 90, Style = (Style)FindResource("DarkTextBox"), VerticalAlignment = VerticalAlignment.Center };

        void Select(string hex)
        {
            foreach (var (h, ring) in swatches)
                ring.Stroke = string.Equals(h, hex, StringComparison.OrdinalIgnoreCase) ? Brushes.White : Brushes.Transparent;
        }

        foreach (var hex in palette)
        {
            var color = ThemeManager.Parse(hex, Colors.Gray);
            var ring = new Shapes.Ellipse { Width = 34, Height = 34, StrokeThickness = 2, Stroke = Brushes.Transparent };
            var dot = new Shapes.Ellipse
            {
                Width = 26, Height = 26, Fill = new SolidColorBrush(color),
                Stroke = new SolidColorBrush(Color.FromArgb(0x60, 0xFF, 0xFF, 0xFF)), StrokeThickness = 1,
            };
            var cell = new Grid { Margin = new Thickness(0, 0, 6, 0), Cursor = Cursors.Hand, Background = Brushes.Transparent, ToolTip = hex };
            cell.Children.Add(ring);
            cell.Children.Add(dot);
            cell.MouseLeftButtonUp += (_, _) =>
            {
                hexBox.Text = hex;
                Select(hex);
                changed(hex);
            };
            swatches.Add((hex, ring));
            row.Children.Add(cell);
        }

        hexBox.LostFocus += (_, _) => ApplyHex();
        hexBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) ApplyHex(); };
        void ApplyHex()
        {
            var text = hexBox.Text.Trim();
            if (!text.StartsWith('#')) text = "#" + text;
            var parsed = ThemeManager.Parse(text, Colors.Transparent);
            if (parsed == Colors.Transparent) { hexBox.Text = current; return; }
            var hex = ThemeManager.ToHex(parsed);
            hexBox.Text = hex;
            current = hex;
            Select(hex);
            changed(hex);
        }

        row.Children.Add(new TextBlock { Text = "Otro:", Margin = new Thickness(10, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.Gray });
        row.Children.Add(hexBox);
        Select(current);
        return row;
    }

    /// <summary>Botón que muestra un atajo; al hacer clic graba la siguiente combinación que presiones.</summary>
    private Button HotkeyButton(Func<Hotkey> get, Action<Hotkey> set)
    {
        var b = DarkButton(get().ToString(), () => { });
        b.MinWidth = 220;
        bool capturing = false;

        void Stop(bool cancelled)
        {
            capturing = false;
            b.Content = get().ToString();
            _host.SuspendHotkeys(false);
            if (cancelled) ReportHotkeys(_host.ApplyHotkeys());
        }

        b.Click += (_, _) =>
        {
            if (capturing) return;
            capturing = true;
            b.Content = "Presiona la combinación…";
            _host.SuspendHotkeys(true); // para que el atajo actual no se dispare mientras grabas
            b.Focus();
        };
        b.LostKeyboardFocus += (_, _) => { if (capturing) Stop(cancelled: true); };
        b.PreviewKeyDown += (_, e) =>
        {
            if (!capturing) return;
            e.Handled = true;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Escape) { Stop(cancelled: true); return; }
            if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift
                or Key.RightShift or Key.LWin or Key.RWin) return; // esperar la tecla principal

            uint mods = 0;
            var m = Keyboard.Modifiers;
            if (m.HasFlag(ModifierKeys.Control)) mods |= Native.MOD_CONTROL;
            if (m.HasFlag(ModifierKeys.Alt)) mods |= Native.MOD_ALT;
            if (m.HasFlag(ModifierKeys.Shift)) mods |= Native.MOD_SHIFT;
            if (m.HasFlag(ModifierKeys.Windows)) mods |= Native.MOD_WIN;
            bool fKey = key is >= Key.F1 and <= Key.F24;
            if (mods == 0 && !fKey)
            {
                b.Content = "Usa Ctrl, Alt, Shift o Win + tecla";
                return;
            }

            var hk = new Hotkey(mods, KeyInterop.VirtualKeyFromKey(key));
            var others = new[] { S.HotkeyZoom, S.HotkeyLiveZoom, S.HotkeyMovePanel, S.HotkeyPause }.Where(o => o != get());
            if (others.Any(o => o.SameAs(hk)))
            {
                b.Content = $"{hk} ya está en uso";
                return;
            }

            set(hk);
            capturing = false;
            b.Content = hk.ToString();
            _host.SuspendHotkeys(false);
            ReportHotkeys(_host.ApplyHotkeys());
            _host.ApplySettings();
        };
        return b;
    }

    private void ReportHotkeys(IReadOnlyList<string> failed)
    {
        if (_hotkeyStatus is null) return;
        _hotkeyStatus.Text = failed.Count == 0
            ? ""
            : "⚠ Estos atajos los usa otro programa y no funcionarán: " + string.Join(", ", failed) + ". Elige otros.";
    }

    // ---------------- Barra de título oscura ----------------

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    private void UseDarkTitleBar()
    {
        int on = 1;
        DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20 /* DWMWA_USE_IMMERSIVE_DARK_MODE */, ref on, sizeof(int));
    }
}
