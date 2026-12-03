using System.Windows.Interop;
using MouseKast.Input;

namespace MouseKast.Zoom;

/// <summary>
/// Atajos globales con RegisterHotKey. A diferencia del hook, Windows "se come" la combinación,
/// así que Ctrl+1 no llega al programa que está debajo (igual que en ZoomIt).
/// </summary>
public sealed class HotkeyManager : IDisposable
{
    private readonly HwndSource _source;
    private readonly Dictionary<int, Action> _actions = [];
    private int _nextId = 1;

    public HotkeyManager()
    {
        // Ventana invisible solo para recibir mensajes (HWND_MESSAGE).
        var p = new HwndSourceParameters("MouseKastHotkeys") { ParentWindow = new IntPtr(-3), Width = 0, Height = 0 };
        _source = new HwndSource(p);
        _source.AddHook(WndProc);
    }

    /// <summary>Registra el atajo. Devuelve false si otro programa ya lo usa (por ejemplo ZoomIt abierto).</summary>
    public bool Register(uint modifiers, uint vk, Action action) =>
        RegisterWithId(modifiers, vk, action, repeat: false) != 0;

    /// <summary>Registra el atajo y devuelve su id (0 si falló). Con repeat=true se repite al mantenerlo.</summary>
    public int RegisterWithId(uint modifiers, uint vk, Action action, bool repeat)
    {
        int id = _nextId++;
        uint mods = repeat ? modifiers : modifiers | Native.MOD_NOREPEAT;
        if (!Native.RegisterHotKey(_source.Handle, id, mods, vk))
        {
            Log.Write($"RegisterHotKey falló (mods=0x{mods:X}, vk=0x{vk:X2}), error {System.Runtime.InteropServices.Marshal.GetLastWin32Error()}");
            return 0;
        }
        _actions[id] = action;
        return id;
    }

    public void UnregisterAll()
    {
        foreach (var id in _actions.Keys.ToList()) Unregister(id);
    }

    public void Unregister(int id)
    {
        if (id != 0 && _actions.Remove(id)) Native.UnregisterHotKey(_source.Handle, id);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Native.WM_HOTKEY && _actions.TryGetValue(wParam.ToInt32(), out var action))
        {
            handled = true;
            action();
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        foreach (var id in _actions.Keys) Native.UnregisterHotKey(_source.Handle, id);
        _actions.Clear();
        _source.Dispose();
    }
}
