using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using MouseKast.Input;

namespace MouseKast.Overlay;

/// <summary>
/// Panel flotante, siempre encima y transparente a los clics.
/// En "modo mover" se vuelve interactivo para arrastrarlo a cualquier lugar.
/// </summary>
public partial class OverlayWindow : Window
{
    private const double DefaultMargin = 40;

    private readonly AppSettings _settings;
    private IntPtr _hwnd;

    public OverlayViewModel ViewModel { get; }

    /// <summary>Se dispara cuando cambia algo que la bandeja del sistema debe reflejar.</summary>
    public event Action? PanelStateChanged;

    public OverlayWindow(AppSettings settings, OverlayViewModel vm)
    {
        _settings = settings;
        ViewModel = vm;
        DataContext = vm;
        InitializeComponent();

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            ApplyWindowStyles();
        };
        Loaded += (_, _) => { EnsureValidAnchor(); Reposition(); };
        SizeChanged += (_, _) => Reposition();
        MouseLeftButtonDown += OnMouseLeftButtonDown;
        Frame.ContextMenuOpening += (_, _) => MenuVertical.IsChecked = _settings.Vertical;
    }

    public bool IsEditMode => ViewModel.IsEditMode;
    public IntPtr Handle => _hwnd;

    public void SetEditMode(bool on)
    {
        if (ViewModel.IsEditMode == on) return;
        ViewModel.IsEditMode = on;
        ApplyWindowStyles();
        if (!on) _settings.Save();
        PanelStateChanged?.Invoke();
    }

    public void SetVertical(bool vertical)
    {
        _settings.Vertical = vertical;
        ViewModel.UpdateAlignment();
        _settings.Save();
        PanelStateChanged?.Invoke();
    }

    private void ApplyWindowStyles()
    {
        if (_hwnd == IntPtr.Zero) return;
        long ex = Native.GetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE).ToInt64();
        ex |= Native.WS_EX_TOOLWINDOW | Native.WS_EX_LAYERED;
        if (ViewModel.IsEditMode)
            ex &= ~(long)(Native.WS_EX_TRANSPARENT | Native.WS_EX_NOACTIVATE);
        else
            ex |= Native.WS_EX_TRANSPARENT | Native.WS_EX_NOACTIVATE; // los clics pasan a la ventana de abajo
        Native.SetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE, new IntPtr(ex));
    }

    private void OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!ViewModel.IsEditMode) return;
        try { DragMove(); } catch (InvalidOperationException) { return; }
        UpdateAnchorFromWindow();
        _settings.Save();
    }

    /// <summary>
    /// Después de arrastrar, decide hacia dónde debe crecer el panel según el cuadrante
    /// de la pantalla en que quedó (p. ej. abajo a la derecha → crece hacia arriba y a la izquierda).
    /// </summary>
    private void UpdateAnchorFromWindow()
    {
        var wa = WorkAreaDips();
        double cx = Left + ActualWidth / 2, cy = Top + ActualHeight / 2;
        _settings.AnchorRight = cx > wa.Left + wa.Width / 2;
        _settings.AnchorBottom = cy > wa.Top + wa.Height / 2;
        _settings.AnchorX = _settings.AnchorRight ? Left + ActualWidth : Left;
        _settings.AnchorY = _settings.AnchorBottom ? Top + ActualHeight : Top;
        ViewModel.UpdateAlignment();
    }

    /// <summary>Lleva el panel a una esquina del monitor donde está, a la distancia del margen elegido.</summary>
    public void SetCorner(bool right, bool bottom, double margin)
    {
        var wa = _hwnd == IntPtr.Zero ? SystemParameters.WorkArea : WorkAreaDips();
        _settings.AnchorRight = right;
        _settings.AnchorBottom = bottom;
        _settings.AnchorX = right ? wa.Right - margin : wa.Left + margin;
        _settings.AnchorY = bottom ? wa.Bottom - margin : wa.Top + margin;
        ViewModel.UpdateAlignment();
        Reposition();
    }

    /// <summary>Vuelve a ubicar el panel después de cambiar ajustes.</summary>
    public void RefreshLayout()
    {
        ViewModel.UpdateAlignment();
        ViewModel.RefreshMouseVisibility();
        UpdateLayout();
        Reposition();
    }

    private void Reposition()
    {
        if (double.IsNaN(_settings.AnchorX) || double.IsNaN(_settings.AnchorY)) return;
        Left = _settings.AnchorRight ? _settings.AnchorX - ActualWidth : _settings.AnchorX;
        Top = _settings.AnchorBottom ? _settings.AnchorY - ActualHeight : _settings.AnchorY;
    }

    private void EnsureValidAnchor()
    {
        bool visible = !double.IsNaN(_settings.AnchorX) && !double.IsNaN(_settings.AnchorY)
            && _settings.AnchorX >= SystemParameters.VirtualScreenLeft
            && _settings.AnchorX <= SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth
            && _settings.AnchorY >= SystemParameters.VirtualScreenTop
            && _settings.AnchorY <= SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight;
        if (visible) return;

        // Por defecto: abajo a la izquierda de la pantalla principal.
        var wa = SystemParameters.WorkArea;
        _settings.AnchorRight = false;
        _settings.AnchorBottom = true;
        _settings.AnchorX = wa.Left + DefaultMargin;
        _settings.AnchorY = wa.Bottom - DefaultMargin;
        ViewModel.UpdateAlignment();
    }

    /// <summary>Área de trabajo del monitor donde está el panel, en unidades WPF.</summary>
    private Rect WorkAreaDips()
    {
        var screen = System.Windows.Forms.Screen.FromHandle(_hwnd);
        var r = screen.WorkingArea;
        var source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget is null) return SystemParameters.WorkArea;
        var m = source.CompositionTarget.TransformFromDevice;
        var tl = m.Transform(new Point(r.Left, r.Top));
        var br = m.Transform(new Point(r.Right, r.Bottom));
        return new Rect(tl, br);
    }

    private void MenuVertical_Click(object sender, RoutedEventArgs e) => SetVertical(MenuVertical.IsChecked);

    private void MenuDone_Click(object sender, RoutedEventArgs e) => SetEditMode(false);
}
