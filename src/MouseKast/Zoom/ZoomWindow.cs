using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MouseKast.Input;
using Drawing = System.Drawing;

namespace MouseKast.Zoom;

/// <summary>
/// Zoom estático estilo ZoomIt: muestra una captura congelada del monitor, ampliada
/// alrededor del cursor. La rueda cambia el nivel; mover el mouse recorre la imagen.
/// </summary>
public sealed class ZoomWindow : Window
{
    public const double MinLevel = 1.0;
    public const double MaxLevel = 12.0;
    private const double WheelStep = 1.25;
    private const double Smoothness = 14; // más alto = sigue más rápido al objetivo

    private readonly Drawing.Rectangle _bounds;
    private readonly ScaleTransform _scale = new(1, 1);
    private double _current = 1;
    private double _target;
    private bool _closing;
    private TimeSpan _lastFrame;

    /// <summary>Último nivel de zoom elegido con la rueda (para recordarlo la próxima vez).</summary>
    public double ChosenLevel { get; private set; }

    public ZoomWindow(BitmapSource capture, Drawing.Rectangle boundsPx, double level, bool smooth = true)
    {
        _bounds = boundsPx;
        _target = Math.Clamp(level, MinLevel, MaxLevel);
        ChosenLevel = _target;

        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;
        ShowInTaskbar = false;
        Background = Brushes.Black;
        Title = "MouseKast Zoom";
        Left = -32000; Top = -32000; Width = 100; Height = 100;

        var image = new Image { Source = capture, Stretch = Stretch.Fill, RenderTransform = _scale };
        // Suave (como ZoomIt) o píxeles nítidos, según los ajustes.
        RenderOptions.SetBitmapScalingMode(image, smooth ? BitmapScalingMode.HighQuality : BitmapScalingMode.NearestNeighbor);
        Content = new Grid { ClipToBounds = true, Children = { image } };

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            // Cubrir exactamente el monitor, en píxeles reales.
            Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, _bounds.X, _bounds.Y, _bounds.Width, _bounds.Height, 0);
        };
        Loaded += (_, _) =>
        {
            Activate();
            Focus();
            CompositionTarget.Rendering += OnRendering;
        };
        Closed += (_, _) => CompositionTarget.Rendering -= OnRendering;

        MouseWheel += (_, e) => ZoomBy(e.Delta > 0 ? WheelStep : 1 / WheelStep);
        MouseRightButtonUp += (_, _) => Exit();
        KeyDown += OnKeyDown;
    }

    public bool IsClosing => _closing;

    public void ZoomBy(double factor)
    {
        if (_closing) return;
        _target = Math.Clamp(_target * factor, MinLevel, MaxLevel);
        ChosenLevel = _target;
    }

    /// <summary>Sale con una animación de alejamiento.</summary>
    public void Exit()
    {
        if (_closing) return;
        _closing = true;
        _target = 1;
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape: Exit(); break;
            case Key.Up or Key.Add or Key.OemPlus: ZoomBy(WheelStep); break;
            case Key.Down or Key.Subtract or Key.OemMinus: ZoomBy(1 / WheelStep); break;
        }
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        double dt = _lastFrame == TimeSpan.Zero ? 1 / 60.0 : Math.Min(0.1, (now - _lastFrame).TotalSeconds);
        _lastFrame = now;
        if (dt <= 0) return;

        _current += (_target - _current) * (1 - Math.Exp(-dt * Smoothness));

        // Ampliar alrededor del cursor: así el borde de la pantalla se alcanza al llevar el mouse al borde.
        var p = Mouse.GetPosition(this);
        _scale.CenterX = Math.Clamp(p.X, 0, ActualWidth);
        _scale.CenterY = Math.Clamp(p.Y, 0, ActualHeight);
        _scale.ScaleX = _scale.ScaleY = _current;

        if (_closing && Math.Abs(_current - 1) < 0.01) Close();
    }
}
