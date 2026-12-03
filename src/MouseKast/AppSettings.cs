using System.IO;
using System.Text.Json;

namespace MouseKast;

/// <summary>Preferencias guardadas en %AppData%\MouseKast\settings.json.</summary>
public sealed class AppSettings
{
    /// <summary>Punto de anclaje del panel en pantalla (unidades WPF). NaN = posición por defecto.</summary>
    public double AnchorX { get; set; } = double.NaN;
    public double AnchorY { get; set; } = double.NaN;
    /// <summary>Si es true, el panel crece hacia la izquierda desde el anclaje.</summary>
    public bool AnchorRight { get; set; }
    /// <summary>Si es true, el panel crece hacia arriba desde el anclaje.</summary>
    public bool AnchorBottom { get; set; } = true;

    public bool Vertical { get; set; } = true;
    public double DisplaySeconds { get; set; } = 2.5;
    public double FadeSeconds { get; set; } = 0.4;
    public int MaxEntries { get; set; } = 6;
    /// <summary>
    /// Opcional: junta las letras escritas seguidas en un solo bloque ("hola").
    /// Desactivado por defecto para que atajos como "A" y luego "M" se vean como teclas separadas.
    /// </summary>
    public bool JoinTypedText { get; set; }
    public double FontSize { get; set; } = 24;
    /// <summary>Muestra los clics y el scroll del mouse en el panel.</summary>
    public bool ShowMouse { get; set; } = true;
    /// <summary>Dibuja un círculo de color en la pantalla donde haces clic.</summary>
    public bool ShowClickRipple { get; set; } = true;
    /// <summary>Nivel de zoom con el que se abre Ctrl+1 (se recuerda el último usado).</summary>
    public double ZoomLevel { get; set; } = 2.0;
    /// <summary>Nivel con el que se abre el zoom en vivo (Ctrl+4).</summary>
    public double LiveZoomLevel { get; set; } = 2.0;
    /// <summary>Zoom estático con imagen suavizada (true) o con píxeles nítidos (false).</summary>
    public bool ZoomSmooth { get; set; } = true;

    // ---------- Estilo ----------
    public string KeyColor { get; set; } = "#3A3D44";
    public string KeyTextColor { get; set; } = "#FFFFFF";
    public string PanelColor { get; set; } = "#181A1F";
    public double PanelOpacity { get; set; } = 0.9;
    public string AccentColor { get; set; } = "#FFC247";
    public double CornerRadius { get; set; } = 12;
    public string MouseLeftColor { get; set; } = "#4FC3F7";
    public string MouseRightColor { get; set; } = "#FF8A65";
    public string MouseMiddleColor { get; set; } = "#81C784";
    /// <summary>Distancia al borde cuando se elige una esquina en los ajustes.</summary>
    public double CornerMargin { get; set; } = 40;

    // ---------- Atajos ----------
    public Hotkey HotkeyZoom { get; set; } = new(Input.Native.MOD_CONTROL, 0x31);         // Ctrl+1
    public Hotkey HotkeyLiveZoom { get; set; } = new(Input.Native.MOD_CONTROL, 0x34);     // Ctrl+4
    public Hotkey HotkeyMovePanel { get; set; } =
        new(Input.Native.MOD_CONTROL | Input.Native.MOD_ALT | Input.Native.MOD_SHIFT, 0x4B); // Ctrl+Alt+Shift+K
    public Hotkey HotkeyPause { get; set; } =
        new(Input.Native.MOD_CONTROL | Input.Native.MOD_ALT | Input.Native.MOD_SHIFT, 0x50); // Ctrl+Alt+Shift+P

    private static string FilePath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MouseKast", "settings.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    /// <summary>Carpeta de ajustes del nombre anterior de la app (KeyViz): se copian la primera vez.</summary>
    private static string LegacyFilePath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "KeyViz", "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (!File.Exists(FilePath) && File.Exists(LegacyFilePath))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                File.Copy(LegacyFilePath, FilePath);
            }
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), JsonOptions) ?? new();
        }
        catch
        {
            // Archivo dañado: usar valores por defecto.
        }
        return new();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, JsonOptions));
        }
        catch
        {
            // No es crítico si no se puede guardar.
        }
    }
}
