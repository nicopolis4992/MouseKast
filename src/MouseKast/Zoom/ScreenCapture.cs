using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using MouseKast.Input;
using Drawing = System.Drawing;

namespace MouseKast.Zoom;

public static class ScreenCapture
{
    /// <summary>Monitor donde está el cursor (límites en píxeles físicos).</summary>
    public static Drawing.Rectangle MonitorUnderCursor()
    {
        Native.GetCursorPos(out var pt);
        return System.Windows.Forms.Screen.FromPoint(new Drawing.Point(pt.X, pt.Y)).Bounds;
    }

    /// <summary>Copia una zona de la pantalla (en píxeles físicos) como imagen para WPF.</summary>
    public static BitmapSource Capture(Drawing.Rectangle bounds)
    {
        using var bmp = new Drawing.Bitmap(bounds.Width, bounds.Height, Drawing.Imaging.PixelFormat.Format32bppRgb);
        using (var g = Drawing.Graphics.FromImage(bmp))
            g.CopyFromScreen(bounds.Location, Drawing.Point.Empty, bounds.Size);

        var hBitmap = bmp.GetHbitmap();
        try
        {
            var src = Imaging.CreateBitmapSourceFromHBitmap(hBitmap, IntPtr.Zero, Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            src.Freeze();
            return src;
        }
        finally
        {
            Native.DeleteObject(hBitmap);
        }
    }
}
