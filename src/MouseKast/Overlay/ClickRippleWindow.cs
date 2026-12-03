using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using MouseKast.Input;

namespace MouseKast.Overlay;

/// <summary>
/// Círculo animado que aparece donde haces clic, del mismo color que el botón en el mouse dibujado.
/// Es una ventana pequeña, transparente a los clics, que se reutiliza en cada clic.
/// </summary>
public sealed class ClickRippleWindow : Window
{
    private const double SizeDip = 90;

    private readonly Ellipse _ring;
    private readonly Ellipse _dot;
    private readonly ScaleTransform _scale = new(0.2, 0.2);
    private IntPtr _hwnd;

    public ClickRippleWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        Width = Height = SizeDip;
        Left = -10000; Top = -10000;
        Opacity = 0;

        _ring = new Ellipse { StrokeThickness = 5, RenderTransform = _scale, RenderTransformOrigin = new Point(0.5, 0.5) };
        _dot = new Ellipse { Width = 14, Height = 14, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var grid = new Grid { IsHitTestVisible = false };
        grid.Children.Add(_ring);
        grid.Children.Add(_dot);
        Content = grid;

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            long ex = Native.GetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE).ToInt64();
            ex |= Native.WS_EX_TRANSPARENT | Native.WS_EX_LAYERED | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE;
            Native.SetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE, new IntPtr(ex));
        };
    }

    public IntPtr Handle => _hwnd;
    /// <summary>Oculta el círculo al instante (para que no quede en una captura de pantalla).</summary>
    public void HideNow()
    {
        BeginAnimation(OpacityProperty, null);
        Opacity = 0;
    }

    /// <summary>Muestra el círculo centrado en (x, y), en píxeles físicos de pantalla.</summary>
    public void Play(int x, int y, Color color)
    {
        if (_hwnd == IntPtr.Zero) return;

        _ring.Stroke = new SolidColorBrush(color);
        _dot.Fill = new SolidColorBrush(Color.FromArgb(0xCC, color.R, color.G, color.B));

        // Posicionar en píxeles reales (evita errores de escala con varios monitores).
        Native.GetWindowRect(_hwnd, out var r);
        int w = r.Right - r.Left, h = r.Bottom - r.Top;
        Native.SetWindowPos(_hwnd, new IntPtr(-1) /* HWND_TOPMOST */, x - w / 2, y - h / 2, 0, 0,
            Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);

        var duration = TimeSpan.FromMilliseconds(450);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        _scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.2, 1, duration) { EasingFunction = ease });
        _scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.2, 1, duration) { EasingFunction = ease });
        BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, duration));
    }
}
