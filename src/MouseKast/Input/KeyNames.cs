using System.Text;

namespace MouseKast.Input;

public enum Modifier { Ctrl, Shift, Alt, Win }

/// <summary>Traduce códigos de tecla virtuales (VK) a etiquetas legibles en español.</summary>
public static class KeyNames
{
    public static Modifier? GetModifier(int vk) => vk switch
    {
        0x11 or 0xA2 or 0xA3 => Modifier.Ctrl,
        0x10 or 0xA0 or 0xA1 => Modifier.Shift,
        0x12 or 0xA4 or 0xA5 => Modifier.Alt,
        0x5B or 0x5C => Modifier.Win,
        _ => null,
    };

    public static string ModifierLabel(Modifier m) => m switch
    {
        Modifier.Ctrl => "Ctrl",
        Modifier.Shift => "Shift",
        Modifier.Alt => "Alt",
        Modifier.Win => "Win",
        _ => m.ToString(),
    };

    private static readonly Dictionary<int, string> Special = new()
    {
        [0x08] = "⌫ Retroceso",
        [0x09] = "Tab ⇥",
        [0x0D] = "Enter ⏎",
        [0x13] = "Pausa",
        [0x14] = "Bloq Mayús",
        [0x1B] = "Esc",
        [0x20] = "Espacio",
        [0x21] = "RePág",
        [0x22] = "AvPág",
        [0x23] = "Fin",
        [0x24] = "Inicio",
        [0x25] = "←",
        [0x26] = "↑",
        [0x27] = "→",
        [0x28] = "↓",
        [0x2C] = "ImpPt",
        [0x2D] = "Insert",
        [0x2E] = "Supr",
        [0x5D] = "Menú",
        [0x60] = "Num 0", [0x61] = "Num 1", [0x62] = "Num 2", [0x63] = "Num 3", [0x64] = "Num 4",
        [0x65] = "Num 5", [0x66] = "Num 6", [0x67] = "Num 7", [0x68] = "Num 8", [0x69] = "Num 9",
        [0x6A] = "Num *",
        [0x6B] = "Num +",
        [0x6D] = "Num -",
        [0x6E] = "Num .",
        [0x6F] = "Num /",
        [0x90] = "Bloq Num",
        [0x91] = "Bloq Despl",
        [0xAD] = "Silencio",
        [0xAE] = "Vol -",
        [0xAF] = "Vol +",
        [0xB0] = "⏭",
        [0xB1] = "⏮",
        [0xB2] = "⏹",
        [0xB3] = "⏯",
    };

    /// <summary>Etiqueta de la tecla tal como aparece en una combinación (p. ej. "A", "F5", "Supr").</summary>
    public static string Label(int vk, int scanCode, bool extended)
    {
        if (vk == 0x0D && extended) return "Num Enter ⏎";
        if (Special.TryGetValue(vk, out var s)) return s;
        if (vk is >= 0x30 and <= 0x39) return ((char)vk).ToString();     // 0-9
        if (vk is >= 0x41 and <= 0x5A) return ((char)vk).ToString();     // A-Z
        if (vk is >= 0x70 and <= 0x87) return "F" + (vk - 0x6F);         // F1-F24

        // Teclas OEM (ñ, coma, guion, tildes...): carácter base según la distribución activa.
        var ch = ToChar(vk, scanCode, shift: false, capsLock: false);
        if (!string.IsNullOrWhiteSpace(ch)) return ch.ToUpperInvariant();

        var sb = new StringBuilder(64);
        int lParam = (scanCode << 16) | (extended ? 1 << 24 : 0);
        if (Native.GetKeyNameText(lParam, sb, sb.Capacity) > 0) return sb.ToString();
        return $"0x{vk:X2}";
    }

    /// <summary>¿La tecla produce texto al escribir (letras, números, signos, espacio)?</summary>
    public static bool IsPrintable(int vk)
    {
        if (vk == 0x20) return true;                       // espacio
        if (vk is >= 0x30 and <= 0x39) return true;        // 0-9
        if (vk is >= 0x41 and <= 0x5A) return true;        // A-Z
        if (vk is >= 0x60 and <= 0x6F && vk != 0x6C) return true; // teclado numérico
        if (vk is >= 0xBA and <= 0xE2) return true;        // OEM
        return false;
    }

    /// <summary>Carácter que produce la tecla con la distribución de teclado de la ventana activa.</summary>
    public static string ToChar(int vk, int scanCode, bool shift, bool capsLock)
    {
        var state = new byte[256];
        if (shift) { state[0x10] = 0x80; state[0xA0] = 0x80; }
        if (capsLock) state[0x14] = 0x01;

        var thread = Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), IntPtr.Zero);
        var layout = Native.GetKeyboardLayout(thread);
        var sb = new StringBuilder(8);
        // wFlags = 0x4: no altera el estado del teclado (no rompe las teclas muertas como la tilde).
        int n = Native.ToUnicodeEx((uint)vk, (uint)scanCode, state, sb, sb.Capacity, 0x4, layout);
        if (n > 0) return sb.ToString(0, n);
        if (n < 0 && sb.Length > 0) return sb.ToString(0, 1); // tecla muerta (´ ¨ ^)
        return "";
    }

    public static bool CapsLockOn => (Native.GetKeyState(0x14) & 0x0001) != 0;
}
