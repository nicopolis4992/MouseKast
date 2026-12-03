namespace MouseKast.Input;

/// <summary>Una combinación terminada: modificadores + tecla o acción del mouse (o solo modificadores).</summary>
public sealed record Combo(IReadOnlyList<Modifier> Modifiers, int? Vk, string? KeyLabel, MouseAction? Mouse = null)
{
    public IEnumerable<string> Labels =>
        Modifiers.Select(KeyNames.ModifierLabel)
            .Concat(KeyLabel is null ? [] : [KeyLabel])
            .Concat(Mouse is null ? [] : ["mouse:" + Mouse]);

    public string Signature => string.Join("+", Labels);

    public bool Is(int vk, params Modifier[] mods) =>
        Vk == vk && Modifiers.Count == mods.Length && mods.All(Modifiers.Contains);
}

/// <summary>
/// Convierte pulsaciones sueltas (bajar/subir tecla) en eventos de alto nivel:
/// combinaciones, texto escrito y modificadores que se mantienen presionados.
/// </summary>
public sealed class ComboTracker
{
    private static readonly Modifier[] Order = [Modifier.Ctrl, Modifier.Shift, Modifier.Alt, Modifier.Win];

    private readonly HashSet<int> _down = [];
    private readonly HashSet<Modifier> _mods = [];
    private readonly HashSet<Modifier> _modsSeen = [];
    private bool _pendingUsed;

    public bool MergeTyping { get; set; }

    /// <summary>Modificadores mantenidos sin tecla principal todavía (lista vacía = ocultar).</summary>
    public event Action<IReadOnlyList<Modifier>>? PendingChanged;
    public event Action<Combo>? ComboPressed;
    public event Action<string>? TextTyped;

    public void Handle(KeyboardHook.KeyEvent e)
    {
        if (e.IsDown) OnDown(e); else OnUp(e);
    }

    private List<Modifier> Ordered(IEnumerable<Modifier> set) => Order.Where(set.Contains).ToList();

    private void OnDown(KeyboardHook.KeyEvent e)
    {
        bool repeat = !_down.Add(e.VkCode);
        var mod = KeyNames.GetModifier(e.VkCode);

        if (mod is { } m)
        {
            if (repeat) return;
            _mods.Add(m);
            _modsSeen.Add(m);
            _pendingUsed = false;
            PendingChanged?.Invoke(Ordered(_mods));
            return;
        }

        if (repeat) return; // ignorar la autorepetición al mantener una tecla

        _pendingUsed = true;
        var mods = Ordered(_mods);
        // Solo se junta como texto lo escrito sin modificadores; Shift+S siempre se muestra como combinación.
        if (MergeTyping && mods.Count == 0 && KeyNames.IsPrintable(e.VkCode))
        {
            var ch = KeyNames.ToChar(e.VkCode, e.ScanCode, false, KeyNames.CapsLockOn);
            if (!string.IsNullOrEmpty(ch) && !char.IsControl(ch[0]))
            {
                PendingChanged?.Invoke([]);
                TextTyped?.Invoke(ch);
                return;
            }
        }

        PendingChanged?.Invoke([]);
        ComboPressed?.Invoke(new Combo(mods, e.VkCode, KeyNames.Label(e.VkCode, e.ScanCode, e.Extended)));
    }

    /// <summary>Clic o scroll: se combina con los modificadores que estén presionados (p. ej. Shift + clic central).</summary>
    public void HandleMouse(MouseAction action)
    {
        _pendingUsed = true; // soltar Ctrl después de Ctrl+clic no debe mostrar "Ctrl" solo
        PendingChanged?.Invoke([]);
        ComboPressed?.Invoke(new Combo(Ordered(_mods), null, null, action));
    }

    private void OnUp(KeyboardHook.KeyEvent e)
    {
        _down.Remove(e.VkCode);
        if (KeyNames.GetModifier(e.VkCode) is not { } m) return;

        // Puede haber dos teclas del mismo modificador (Shift izq. y der.).
        bool stillHeld = _down.Any(vk => KeyNames.GetModifier(vk) == m);
        if (!stillHeld) _mods.Remove(m);

        if (_mods.Count > 0)
        {
            if (!_pendingUsed) PendingChanged?.Invoke(Ordered(_mods));
            return;
        }

        PendingChanged?.Invoke([]);
        if (!_pendingUsed && _modsSeen.Count > 0)
            ComboPressed?.Invoke(new Combo(Ordered(_modsSeen), null, null)); // p. ej. solo "Ctrl"
        _modsSeen.Clear();
        _pendingUsed = false;
    }

    /// <summary>Olvida el estado (por ejemplo al pausar).</summary>
    public void Reset()
    {
        _down.Clear();
        _mods.Clear();
        _modsSeen.Clear();
        _pendingUsed = false;
    }
}
