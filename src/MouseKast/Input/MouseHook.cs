using System.ComponentModel;
using System.Runtime.InteropServices;

namespace MouseKast.Input;

public enum MouseAction { Left, Right, Middle, X1, X2, WheelUp, WheelDown, WheelLeft, WheelRight }

/// <summary>Hook global del mouse (WH_MOUSE_LL). Ignora el movimiento para no gastar recursos.</summary>
public sealed class MouseHook : IDisposable
{
    /// <summary>Evento de mouse. X/Y en píxeles físicos de pantalla. IsDown=false para soltar botón.</summary>
    public readonly record struct MouseEvent(MouseAction Action, bool IsDown, int X, int Y);

    private readonly Native.LowLevelProc _proc;
    private IntPtr _hook;

    public event Action<MouseEvent>? MouseChanged;

    /// <summary>Se consulta con cada giro de rueda (delta); si devuelve true, la rueda se consume.</summary>
    public Func<int, bool>? WheelFilter { get; set; }

    public MouseHook()
    {
        _proc = HookProc;
        _hook = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, _proc, Native.GetModuleHandle(null), 0);
        if (_hook == IntPtr.Zero)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "No se pudo instalar el hook del mouse.");
    }

    private IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            int msg = wParam.ToInt32();
            // WM_MOUSEMOVE (0x200) llega cientos de veces por segundo: salir lo antes posible.
            if (msg != 0x0200)
            {
                try
                {
                    if (msg == Native.WM_MOUSEWHEEL && WheelFilter is { } filter)
                    {
                        var d = Marshal.PtrToStructure<Native.MSLLHOOKSTRUCT>(lParam);
                        // true = la rueda la usa MouseKast (p. ej. Ctrl+rueda en el zoom en vivo) y no llega al programa.
                        if (filter(unchecked((short)(d.mouseData >> 16)))) return new IntPtr(1);
                    }
                    Process(msg, lParam);
                }
                catch { /* nunca romper la cadena de hooks */ }
            }
        }
        return Native.CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    private void Process(int msg, IntPtr lParam)
    {
        var d = Marshal.PtrToStructure<Native.MSLLHOOKSTRUCT>(lParam);
        short hi = unchecked((short)(d.mouseData >> 16));
        MouseAction? action = null;
        bool down = true;

        switch (msg)
        {
            case Native.WM_LBUTTONDOWN: action = MouseAction.Left; break;
            case Native.WM_LBUTTONUP: action = MouseAction.Left; down = false; break;
            case Native.WM_RBUTTONDOWN: action = MouseAction.Right; break;
            case Native.WM_RBUTTONUP: action = MouseAction.Right; down = false; break;
            case Native.WM_MBUTTONDOWN: action = MouseAction.Middle; break;
            case Native.WM_MBUTTONUP: action = MouseAction.Middle; down = false; break;
            case Native.WM_XBUTTONDOWN: action = hi == 1 ? MouseAction.X1 : MouseAction.X2; break;
            case Native.WM_XBUTTONUP: action = hi == 1 ? MouseAction.X1 : MouseAction.X2; down = false; break;
            case Native.WM_MOUSEWHEEL: action = hi > 0 ? MouseAction.WheelUp : MouseAction.WheelDown; break;
            case Native.WM_MOUSEHWHEEL: action = hi > 0 ? MouseAction.WheelRight : MouseAction.WheelLeft; break;
        }

        if (action is { } a)
            MouseChanged?.Invoke(new MouseEvent(a, down, d.pt.X, d.pt.Y));
    }

    public static bool IsWheel(MouseAction a) => a >= MouseAction.WheelUp;

    public void Dispose()
    {
        if (_hook != IntPtr.Zero)
        {
            Native.UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        }
    }
}
