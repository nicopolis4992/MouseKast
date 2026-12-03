using System.ComponentModel;
using System.Runtime.InteropServices;

namespace MouseKast.Input;

/// <summary>Hook global de teclado (WH_KEYBOARD_LL). Debe crearse en un hilo con bucle de mensajes (el hilo de UI).</summary>
public sealed class KeyboardHook : IDisposable
{
    public readonly record struct KeyEvent(int VkCode, int ScanCode, bool Extended, bool IsDown);

    private readonly Native.LowLevelProc _proc; // referencia viva para que el GC no la recolecte
    private IntPtr _hook;

    public event Action<KeyEvent>? KeyChanged;

    public KeyboardHook()
    {
        _proc = HookProc;
        _hook = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, _proc, Native.GetModuleHandle(null), 0);
        if (_hook == IntPtr.Zero)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "No se pudo instalar el hook de teclado.");
    }

    private IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            int msg = wParam.ToInt32();
            bool down = msg is Native.WM_KEYDOWN or Native.WM_SYSKEYDOWN;
            bool up = msg is Native.WM_KEYUP or Native.WM_SYSKEYUP;
            if (down || up)
            {
                var data = Marshal.PtrToStructure<Native.KBDLLHOOKSTRUCT>(lParam);
                try
                {
                    KeyChanged?.Invoke(new KeyEvent((int)data.vkCode, (int)data.scanCode, (data.flags & 0x01) != 0, down));
                }
                catch
                {
                    // Nunca dejar que una excepción rompa la cadena de hooks del sistema.
                }
            }
        }
        return Native.CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    public void Dispose()
    {
        if (_hook != IntPtr.Zero)
        {
            Native.UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        }
    }
}
