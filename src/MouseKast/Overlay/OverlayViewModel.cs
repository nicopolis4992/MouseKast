using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using MouseKast.Input;

namespace MouseKast.Overlay;

public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        return true;
    }

    protected void Raise([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public enum PartKind { Key, Plus, Text, Info, Mouse, Count }

/// <summary>
/// Parte de un bloque. Para PartKind.Mouse, <see cref="Mouse"/> indica qué se ilumina
/// ("Left", "Right", "Middle", "X1", "X2", "Wheel") y <see cref="Text"/> es la flecha del scroll o el botón extra.
/// </summary>
public sealed record Part(string Text, PartKind Kind, string Mouse = "")
{
    public bool HasText => Text.Length > 0;

    public static Part FromMouse(MouseAction a) => a switch
    {
        MouseAction.Left => new Part("", PartKind.Mouse, "Left"),
        MouseAction.Right => new Part("", PartKind.Mouse, "Right"),
        MouseAction.Middle => new Part("", PartKind.Mouse, "Middle"),
        MouseAction.X1 => new Part("X1", PartKind.Mouse, "X1"),
        MouseAction.X2 => new Part("X2", PartKind.Mouse, "X2"),
        MouseAction.WheelUp => new Part("▲", PartKind.Mouse, "Wheel"),
        MouseAction.WheelDown => new Part("▼", PartKind.Mouse, "Wheel"),
        MouseAction.WheelLeft => new Part("◀", PartKind.Mouse, "Wheel"),
        MouseAction.WheelRight => new Part("▶", PartKind.Mouse, "Wheel"),
        _ => new Part("", PartKind.Mouse),
    };
}

/// <summary>Un bloque del panel: una combinación, un texto escrito o un aviso.</summary>
public sealed class EntryViewModel : Observable
{
    private int _count = 1;
    private double _opacity = 1;
    private string _text = "";

    public ObservableCollection<Part> Parts { get; } = [];
    public string Signature { get; private set; } = "";
    public bool IsText { get; init; }
    public bool IsPending { get; init; }
    public DateTime LastUpdate { get; set; } = DateTime.UtcNow;

    public int Count
    {
        get => _count;
        set { if (Set(ref _count, value)) { Raise(nameof(CountText)); Raise(nameof(ShowCount)); } }
    }

    public string CountText => $"×{Count}";
    public bool ShowCount => Count > 1;

    public double Opacity { get => _opacity; set => Set(ref _opacity, value); }

    /// <summary>Mientras un botón del mouse sigue presionado (p. ej. arrastrando) el bloque no se desvanece.</summary>
    public bool IsHeld { get; set; }

    public static EntryViewModel FromCombo(Combo combo)
    {
        var e = new EntryViewModel();
        foreach (var m in combo.Modifiers)
        {
            if (e.Parts.Count > 0) e.Parts.Add(new Part("+", PartKind.Plus));
            e.Parts.Add(new Part(KeyNames.ModifierLabel(m), PartKind.Key));
        }
        if (combo.KeyLabel is { } key)
        {
            if (e.Parts.Count > 0) e.Parts.Add(new Part("+", PartKind.Plus));
            e.Parts.Add(new Part(key, PartKind.Key));
        }
        if (combo.Mouse is { } mouse)
        {
            if (e.Parts.Count > 0) e.Parts.Add(new Part("+", PartKind.Plus));
            e.Parts.Add(Part.FromMouse(mouse));
        }
        e.Signature = combo.Signature;
        return e;
    }

    public static EntryViewModel FromLabels(IEnumerable<string> labels, bool pending = false)
    {
        var e = new EntryViewModel { IsPending = pending };
        e.SetLabels(labels);
        return e;
    }

    public void SetLabels(IEnumerable<string> labels)
    {
        var list = labels.ToList();
        Parts.Clear();
        for (int i = 0; i < list.Count; i++)
        {
            if (i > 0) Parts.Add(new Part("+", PartKind.Plus));
            Parts.Add(new Part(list[i], PartKind.Key));
        }
        if (IsPending) Parts.Add(new Part("+", PartKind.Plus));
        Signature = string.Join("+", list);
    }

    /// <summary>Fila de teclas sueltas (sin modificadores) mostradas una al lado de la otra: [A] [M].</summary>
    public bool IsSequence { get; init; }

    private const int MaxSequenceKeys = 10;

    public static EntryViewModel Sequence(string label)
    {
        var e = new EntryViewModel { IsSequence = true };
        e.AppendKey(label);
        return e;
    }

    private string? _lastKey;
    private int _lastKeyCount;

    /// <summary>Agrega una tecla a la fila. Si es la misma que la anterior se muestra como contador: [G] ×5.</summary>
    public void AppendKey(string label)
    {
        if (label == _lastKey && Parts.Count > 0)
        {
            _lastKeyCount++;
            var count = new Part($"×{_lastKeyCount}", PartKind.Count);
            if (Parts[^1].Kind == PartKind.Count) Parts[^1] = count;
            else Parts.Add(count);
            return;
        }
        _lastKey = label;
        _lastKeyCount = 1;
        Parts.Add(new Part(label, PartKind.Key));
        while (Parts.Count > MaxSequenceKeys) Parts.RemoveAt(0);
        // No dejar un contador suelto al principio de la fila.
        while (Parts.Count > 0 && Parts[0].Kind == PartKind.Count) Parts.RemoveAt(0);
    }

    public static EntryViewModel FromText(string text)
    {
        var e = new EntryViewModel { IsText = true };
        e.AppendText(text);
        return e;
    }

    public string Text => _text;

    public void AppendText(string s)
    {
        _text += s;
        const int max = 28;
        var shown = _text.Length > max ? "…" + _text[^max..] : _text;
        shown = shown.Replace(' ', '␣');
        Parts.Clear();
        Parts.Add(new Part(shown, PartKind.Text));
    }

    public static EntryViewModel Info(string text)
    {
        var e = new EntryViewModel();
        e.Parts.Add(new Part(text, PartKind.Info));
        e.Signature = "info:" + text;
        return e;
    }
}

public sealed class OverlayViewModel : Observable
{
    private readonly AppSettings _settings;
    private EntryViewModel? _pending;
    private bool _isEditMode;
    private HorizontalAlignment _itemHAlign;
    private VerticalAlignment _itemVAlign;

    /// <summary>Tiempo máximo entre letras para seguir juntándolas en el mismo bloque.</summary>
    private static readonly TimeSpan TypingMerge = TimeSpan.FromSeconds(1.2);

    public ObservableCollection<EntryViewModel> Entries { get; } = [];

    public OverlayViewModel(AppSettings settings)
    {
        _settings = settings;
        UpdateAlignment();
    }

    public double FontSize => _settings.FontSize;
    public System.Windows.Controls.Orientation Orientation =>
        _settings.Vertical ? System.Windows.Controls.Orientation.Vertical : System.Windows.Controls.Orientation.Horizontal;

    public bool IsEditMode { get => _isEditMode; set => Set(ref _isEditMode, value); }
    public HorizontalAlignment ItemHAlign { get => _itemHAlign; private set => Set(ref _itemHAlign, value); }
    public VerticalAlignment ItemVAlign { get => _itemVAlign; private set => Set(ref _itemVAlign, value); }

    public void UpdateAlignment()
    {
        ItemHAlign = _settings.AnchorRight ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        ItemVAlign = _settings.AnchorBottom ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        Raise(nameof(Orientation));
    }

    public void ShowPending(IReadOnlyList<Modifier> mods)
    {
        if (mods.Count == 0)
        {
            if (_pending != null) { Entries.Remove(_pending); _pending = null; }
            return;
        }

        var labels = mods.Select(KeyNames.ModifierLabel);
        if (_pending == null)
        {
            _pending = EntryViewModel.FromLabels(labels, pending: true);
            Add(_pending);
        }
        else
        {
            _pending.SetLabels(labels);
        }
    }

    public void ShowCombo(Combo combo)
    {
        ShowPending([]);
        var last = Entries.LastOrDefault();
        var now = DateTime.UtcNow;
        var visible = TimeSpan.FromSeconds(_settings.DisplaySeconds);

        // Clics y scroll sin modificadores solo se ven en el mouse fijo, no en la lista.
        if (combo.Mouse is not null && combo.Modifiers.Count == 0) return;

        // Teclas sueltas: se agregan en la misma fila, una al lado de la otra.
        if (combo.Modifiers.Count == 0 && combo.KeyLabel is { } key)
        {
            if (last is { IsSequence: true } && now - last.LastUpdate < visible)
            {
                last.AppendKey(key);
                Touch(last);
            }
            else
            {
                Add(EntryViewModel.Sequence(key));
            }
            return;
        }

        // Combinaciones y clics: cada uno en su propia fila (con contador si se repite).
        EntryViewModel entry;
        if (last is { IsText: false, IsPending: false, IsSequence: false } && last.Signature == combo.Signature
            && now - last.LastUpdate < visible)
        {
            last.Count++;
            Touch(last);
            entry = last;
        }
        else
        {
            entry = EntryViewModel.FromCombo(combo);
            Add(entry);
        }

        // Un botón presionado se queda visible hasta que lo sueltes (útil al arrastrar u orbitar en Blender).
        if (combo.Mouse is { } m && !MouseHook.IsWheel(m))
        {
            entry.IsHeld = true;
            _held[m] = entry;
        }
    }

    private readonly Dictionary<MouseAction, EntryViewModel> _held = [];

    // ---------- Mouse fijo (siempre visible en la parte superior del panel) ----------

    private bool _liveLeft, _liveRight, _liveMiddle, _liveSide;
    private string _liveWheel = "";
    private DateTime _wheelUntil;

    public bool ShowLiveMouse => _settings.ShowMouse;
    public bool LiveLeft { get => _liveLeft; private set => Set(ref _liveLeft, value); }
    public bool LiveRight { get => _liveRight; private set => Set(ref _liveRight, value); }
    public bool LiveMiddle { get => _liveMiddle; private set => Set(ref _liveMiddle, value); }
    public bool LiveSide { get => _liveSide; private set => Set(ref _liveSide, value); }
    /// <summary>Flecha del último scroll (▲ ▼ ◀ ▶); se borra sola después de un momento.</summary>
    public string LiveWheel
    {
        get => _liveWheel;
        private set { if (Set(ref _liveWheel, value)) Raise(nameof(LiveWheelActive)); }
    }
    public bool LiveWheelActive => _liveWheel.Length > 0;

    public void RefreshMouseVisibility() => Raise(nameof(ShowLiveMouse));

    /// <summary>Actualiza el mouse fijo: ilumina el botón mientras está presionado y muestra la flecha del scroll.</summary>
    public void SetLiveMouse(MouseAction action, bool down)
    {
        switch (action)
        {
            case MouseAction.Left: LiveLeft = down; break;
            case MouseAction.Right: LiveRight = down; break;
            case MouseAction.Middle: LiveMiddle = down; break;
            case MouseAction.X1 or MouseAction.X2: LiveSide = down; break;
            default:
                LiveWheel = Part.FromMouse(action).Text;
                _wheelUntil = DateTime.UtcNow.AddMilliseconds(350);
                break;
        }
    }

    public void ReleaseMouse(MouseAction action)
    {
        if (_held.Remove(action, out var e))
        {
            e.IsHeld = false;
            Touch(e);
        }
    }

    public void ShowText(string s)
    {
        var last = Entries.LastOrDefault();
        if (last is { IsText: true } && DateTime.UtcNow - last.LastUpdate < TypingMerge)
        {
            last.AppendText(s);
            Touch(last);
            return;
        }
        Add(EntryViewModel.FromText(s));
    }

    public void ShowInfo(string text) => Add(EntryViewModel.Info(text));

    public void Clear()
    {
        Entries.Clear();
        _held.Clear();
        _pending = null;
    }

    private static void Touch(EntryViewModel e)
    {
        e.LastUpdate = DateTime.UtcNow;
        e.Opacity = 1;
    }

    private void Add(EntryViewModel e)
    {
        // El bloque pendiente (modificadores mantenidos) siempre queda al final.
        if (_pending != null && e != _pending && Entries.Contains(_pending))
            Entries.Insert(Entries.IndexOf(_pending), e);
        else
            Entries.Add(e);

        while (Entries.Count > Math.Max(1, _settings.MaxEntries))
        {
            var oldest = Entries.First(x => x != _pending);
            Entries.Remove(oldest);
        }
    }

    /// <summary>Se llama periódicamente para desvanecer y quitar bloques viejos.</summary>
    public void Tick()
    {
        var now = DateTime.UtcNow;
        if (LiveWheelActive && now > _wheelUntil) LiveWheel = "";
        for (int i = Entries.Count - 1; i >= 0; i--)
        {
            var e = Entries[i];
            if (e.IsPending || e.IsHeld) continue;
            double age = (now - e.LastUpdate).TotalSeconds - _settings.DisplaySeconds;
            if (age <= 0) { e.Opacity = 1; continue; }
            double o = 1 - age / Math.Max(0.01, _settings.FadeSeconds);
            if (o <= 0) Entries.RemoveAt(i);
            else e.Opacity = o;
        }
    }
}
