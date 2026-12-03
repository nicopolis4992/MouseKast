using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MouseKast.Input;

namespace MouseKast.Zoom;

/// <summary>
/// Ventana para las ANIMACIONES del zoom en vivo (entrar, salir o cambiar de nivel).
/// Muestra una foto de la pantalla y la amplía con la tarjeta gráfica, así la animación va a la
/// velocidad del monitor y con movimiento suave (sin saltos de píxel). Al terminar la animación
/// la lupa "en vivo" toma su lugar.
///
/// La ventana se crea una sola vez y se queda sobre el monitor pero "oculta" por DWM (cloak): así WPF sigue
/// dibujándola y, cuando se muestra, ya tiene la foto correcta. (Si se dejaba fuera de la pantalla, WPF no la
/// redibujaba y al mostrarla aparecía un cuadro viejo de la pantalla completa.)
/// </summary>
public sealed class ZoomFrameWindow : Window
{
    private readonly Image _image = new() { Stretch = Stretch.Fill };
    private readonly MatrixTransform _transform = new();
    private System.Drawing.Rectangle _screen;
    private IntPtr _hwnd;

    public ZoomFrameWindow()
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Background = Brushes.Black;
        Title = "MouseKastZoomFrame";
        Left = -32000; Top = -32000; Width = 100; Height = 100;

        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.Linear);
        _image.RenderTransform = _transform;
        var canvas = new Canvas { ClipToBounds = true, IsHitTestVisible = false };
        canvas.Children.Add(_image);
        Content = canvas;

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            long ex = Native.GetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE).ToInt64();
            ex |= Native.WS_EX_TRANSPARENT | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE;
            Native.SetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE, new IntPtr(ex));
            Cloak(true);
        };
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    private const int DWMWA_CLOAK = 13;

    private void Cloak(bool on)
    {
        int v = on ? 1 : 0;
        DwmSetWindowAttribute(_hwnd, DWMWA_CLOAK, ref v, sizeof(int));
    }

    public IntPtr Handle => _hwnd;
    public bool IsOnScreen { get; private set; }

    private double Dpi => VisualTreeHelper.GetDpi(this).DpiScaleX;

    /// <summary>Carga la foto de la pantalla (todavía oculta) y pone la ventana sobre el monitor.</summary>
    public void SetImage(BitmapSource image, System.Drawing.Rectangle screen)
    {
        _screen = screen;
        _image.Source = image;
        if (_hwnd != IntPtr.Zero)
            Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, screen.X, screen.Y, screen.Width, screen.Height, Native.SWP_NOACTIVATE);
        double dpi = Dpi;
        _image.Width = screen.Width / dpi;
        _image.Height = screen.Height / dpi;
    }

    /// <summary>Encuadra la foto: escala s y esquina superior izquierda visible (camX, camY) en píxeles reales.</summary>
    public void SetView(double s, double camX, double camY)
    {
        double dpi = Dpi;
        _transform.Matrix = new Matrix(s, 0, 0, s, -camX * s / dpi, -camY * s / dpi);
    }

    /// <summary>Muestra la ventana (cuando ya tiene la foto dibujada).</summary>
    public void MoveOnScreen()
    {
        if (_hwnd == IntPtr.Zero) return;
        Native.BringToTop(_hwnd);
        Cloak(false);
        IsOnScreen = true;
    }

    /// <summary>La oculta (sin cerrarla) y libera la foto.</summary>
    public void Park()
    {
        if (_hwnd != IntPtr.Zero) Cloak(true);
        IsOnScreen = false;
    }
}
