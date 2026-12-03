using MouseKast.Input;

namespace MouseKast;

/// <summary>Un atajo de teclado configurable: modificadores (MOD_*) + tecla virtual.</summary>
public sealed class Hotkey
{
    public uint Mods { get; set; }
    public int Vk { get; set; }

    public Hotkey() { }
    public Hotkey(uint mods, int vk) { Mods = mods; Vk = vk; }

    public bool IsEmpty => Vk == 0;

    public override string ToString()
    {
        if (IsEmpty) return "(sin asignar)";
        var parts = new List<string>();
        if ((Mods & Native.MOD_CONTROL) != 0) parts.Add("Ctrl");
        if ((Mods & Native.MOD_ALT) != 0) parts.Add("Alt");
        if ((Mods & Native.MOD_SHIFT) != 0) parts.Add("Shift");
        if ((Mods & Native.MOD_WIN) != 0) parts.Add("Win");
        parts.Add(KeyNames.Label(Vk, (int)Native.MapVirtualKey((uint)Vk, 0), false));
        return string.Join(" + ", parts);
    }

    /// <summary>¿La combinación detectada por el hook es este atajo?</summary>
    public bool Matches(Combo combo)
    {
        if (IsEmpty || combo.Vk != Vk) return false;
        uint mods = 0;
        foreach (var m in combo.Modifiers)
            mods |= m switch
            {
                Modifier.Ctrl => Native.MOD_CONTROL,
                Modifier.Alt => Native.MOD_ALT,
                Modifier.Shift => Native.MOD_SHIFT,
                Modifier.Win => Native.MOD_WIN,
                _ => 0,
            };
        return mods == Mods;
    }

    public bool SameAs(Hotkey other) => other.Mods == Mods && other.Vk == Vk;
}
