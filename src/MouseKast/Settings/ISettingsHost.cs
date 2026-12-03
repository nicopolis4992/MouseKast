namespace MouseKast.Settings;

/// <summary>Lo que la ventana de ajustes necesita de la app para aplicar los cambios en vivo.</summary>
public interface ISettingsHost
{
    AppSettings Settings { get; }

    /// <summary>Aplica colores, tamaños, disposición y opciones del panel (y guarda).</summary>
    void ApplySettings();

    /// <summary>Vuelve a registrar los atajos; devuelve los que no se pudieron registrar.</summary>
    IReadOnlyList<string> ApplyHotkeys();

    /// <summary>Suspende los atajos globales mientras se está grabando uno nuevo.</summary>
    void SuspendHotkeys(bool suspend);

    void StartMovePanel();
    void SetCorner(bool right, bool bottom);

    bool Paused { get; set; }
}
