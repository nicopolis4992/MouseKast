using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MouseKast.Input;

namespace MouseKast.Zoom;

/// <summary>
/// Cursor dibujado por MouseKast durante el zoom en vivo.
///
/// Durante el zoom el puntero real de Windows sigue sobre el contenido real (por eso los clics, el
/// "hover" y el arrastre funcionan bien), pero se oculta y en su lugar se dibuja este cursor en el
/// punto de la imagen ampliada que corresponde. Así la cámara puede quedarse quieta y moverse solo
/// cuando el cursor empuja los bordes, como en ZoomIt.
/// </summary>
public sealed class ZoomCursor : Window
{
    // ---------- Win32 ----------
    [StructLayout(LayoutKind.Sequential)]
    private struct CURSORINFO { public int cbSize, flags; public IntPtr hCursor; public Native.POINT pt; }

    [StructLayout(LayoutKind.Sequential)]
    private struct ICONINFO { public bool fIcon; public int xHotspot, yHotspot; public IntPtr hbmMask, hbmColor; }

    [DllImport("user32.dll")] private static extern bool GetCursorInfo(ref CURSORINFO ci);
    [DllImport("user32.dll")] private static extern bool GetIconInfo(IntPtr h, out ICONINFO ii);
    [DllImport("user32.dll")] private static extern IntPtr CopyIcon(IntPtr h);
    [DllImport("user32.dll")] private static extern bool DestroyCursor(IntPtr h);
    [DllImport("user32.dll")] private static extern IntPtr LoadCursor(IntPtr inst, IntPtr id);
    [DllImport("user32.dll")] private static extern bool SetSystemCursor(IntPtr cursor, uint id);
    [DllImport("user32.dll")] private static extern IntPtr CreateCursor(IntPtr inst, int x, int y, int w, int h, byte[] and, byte[] xor);
    [DllImport("user32.dll")] private static extern bool SystemParametersInfo(uint action, uint p1, IntPtr p2, uint flags);
    // Oculta TODOS los punteros (también los propios de programas como Blender, que no son del sistema).
    // Requiere MagInitialize (lo hace LiveZoom antes de usar este cursor).
    [DllImport("Magnification.dll")] private static extern bool MagShowSystemCursor(bool show);

    /// <summary>Tamaño máximo del cursor dibujado respecto al normal.</summary>
    private const double MaxCursorScale = 4.0;
    private double _sizeScale = 1;

    private const uint SPI_SETCURSORS = 0x0057;

    private static readonly uint[] SystemCursors =
    [
        32512, 32513, 32514, 32515, 32516, 32642, 32643, 32644, 32645, 32646, 32648, 32649, 32650, 32651,
    ];

    /// <summary>Marca en disco: si MouseKast se cerrara de golpe con el puntero oculto, al volver a abrir se restaura.</summary>
    private static readonly string Marker = Path.Combine(Path.GetTempPath(), "MouseKast.cursor-hidden");

    private readonly Image _image = new() { Stretch = Stretch.Fill };
    private readonly Dictionary<IntPtr, IntPtr> _originals = new();          // cursor del sistema -> copia visible
    private readonly Dictionary<IntPtr, (BitmapSource Img, int Hx, int Hy)> _cache = new();
    private IntPtr _hwnd;
    private IntPtr _lastCursor;
    private int _hx, _hy, _w, _h;
    private bool _systemHidden;

    public ZoomCursor()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        Width = Height = 32;
        Left = -10000; Top = -10000;
        Title = "MouseKastZoomCursor";
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);
        Content = _image;
        IsHitTestVisible = false;

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            long ex = Native.GetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE).ToInt64();
            ex |= Native.WS_EX_TRANSPARENT | Native.WS_EX_LAYERED | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE;
            Native.SetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE, new IntPtr(ex));
        };
    }

    public IntPtr Handle => _hwnd;

    /// <summary>Si la vez anterior MouseKast se cerró con el puntero oculto, lo devuelve a la normalidad.</summary>
    public static void RestoreIfNeeded()
    {
        if (!File.Exists(Marker)) return;
        SystemParametersInfo(SPI_SETCURSORS, 0, IntPtr.Zero, 0);
        try { File.Delete(Marker); } catch { }
    }

    /// <summary>Oculta el puntero de Windows (guardando una copia visible de cada forma para dibujarla).</summary>
    public void HideSystemCursor()
    {
        if (_systemHidden) return;
        try { File.WriteAllText(Marker, "1"); } catch { }
        var and = Enumerable.Repeat((byte)0xFF, 32 * 32 / 8).ToArray();
        var xor = new byte[32 * 32 / 8];
        foreach (var id in SystemCursors)
        {
            var sys = LoadCursor(IntPtr.Zero, new IntPtr(id));
            if (sys == IntPtr.Zero) continue;
            if (!_originals.ContainsKey(sys)) _originals[sys] = CopyIcon(sys);
            var blank = CreateCursor(Native.GetModuleHandle(null), 0, 0, 32, 32, and, xor);
            SetSystemCursor(blank, id); // Windows se queda con "blank"
        }
        MagShowSystemCursor(false);
        _systemHidden = true;
    }

    /// <summary>Devuelve los punteros normales de Windows.</summary>
    public void RestoreSystemCursor()
    {
        if (!_systemHidden) return;
        MagShowSystemCursor(true);
        SystemParametersInfo(SPI_SETCURSORS, 0, IntPtr.Zero, 0);
        _systemHidden = false;
        try { File.Delete(Marker); } catch { }
        foreach (var copy in _originals.Values) DestroyCursor(copy);
        _originals.Clear();
        _cache.Clear();
        _lastCursor = IntPtr.Zero;
    }

    /// <summary>
    /// Dibuja el cursor con su punta en (x, y), píxeles físicos de pantalla. "zoom" es el nivel actual:
    /// el cursor crece con él (hasta MaxCursorScale) para que no se vea diminuto junto al contenido ampliado.
    /// </summary>
    public void MoveTo(int x, int y, double zoom = 1)
    {
        _sizeScale = Math.Clamp(zoom, 1, MaxCursorScale);
        if (_hwnd == IntPtr.Zero) return;
        var ci = new CURSORINFO { cbSize = Marshal.SizeOf<CURSORINFO>() };
        if (!GetCursorInfo(ref ci)) return;

        if (ci.hCursor != _lastCursor)
        {
            _lastCursor = ci.hCursor;
            if (ci.hCursor == IntPtr.Zero || (ci.flags & 1) == 0)
            {
                _image.Source = null;
            }
            else if (Load(ci.hCursor) is { } c)
            {
                _image.Source = c.Img;
                _hx = c.Hx; _hy = c.Hy;
                _w = c.Img.PixelWidth; _h = c.Img.PixelHeight;
            }
        }

        double k = _sizeScale;
        Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST,
            x - (int)Math.Round(_hx * k), y - (int)Math.Round(_hy * k),
            Math.Max(1, (int)Math.Round(_w * k)), Math.Max(1, (int)Math.Round(_h * k)),
            Native.SWP_NOACTIVATE);
    }

    private (BitmapSource Img, int Hx, int Hy)? Load(IntPtr cursor)
    {
        if (_cache.TryGetValue(cursor, out var hit)) return hit;
        // Si es un puntero del sistema (oculto), dibujar la copia visible que guardamos.
        var source = _originals.TryGetValue(cursor, out var copy) ? copy : cursor;
        try
        {
            if (!GetIconInfo(source, out var ii)) return null;
            if (ii.hbmMask != IntPtr.Zero) Native.DeleteObject(ii.hbmMask);
            if (ii.hbmColor != IntPtr.Zero) Native.DeleteObject(ii.hbmColor);
            var img = Imaging.CreateBitmapSourceFromHIcon(source, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            img.Freeze();
            var entry = (img, ii.xHotspot, ii.yHotspot);
            _cache[cursor] = entry;
            return entry;
        }
        catch (Exception ex)
        {
            Log.Write("No se pudo dibujar el cursor: " + ex.Message);
            return null;
        }
    }

    public void HideNow()
    {
        if (_hwnd != IntPtr.Zero)
            Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, -10000, -10000, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }
}
