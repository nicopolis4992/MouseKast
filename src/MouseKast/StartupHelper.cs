using Microsoft.Win32;

namespace MouseKast;

/// <summary>"Iniciar con Windows": entrada en HKCU\...\Run (solo para el usuario actual, no necesita administrador).</summary>
public static class StartupHelper
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "MouseKast";
    private const string LegacyValueName = "KeyViz"; // nombre anterior de la app

    /// <summary>Si estaba registrado con el nombre anterior, lo cambia al nuevo (apuntando a este .exe).</summary>
    public static void MigrateLegacy()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            if (key?.GetValue(LegacyValueName) is not string) return;
            key.DeleteValue(LegacyValueName, throwOnMissingValue: false);
            Set(true);
        }
        catch { /* no es crítico */ }
    }

    public static bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) is string;
        }
    }

    public static void Set(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled && Environment.ProcessPath is { } exe)
            key.SetValue(ValueName, $"\"{exe}\"");
        else
            key.DeleteValue(ValueName, throwOnMissingValue: false);
    }
}
