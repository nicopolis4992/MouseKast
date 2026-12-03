using System.IO;

namespace KeyViz;

/// <summary>Registro simple para diagnosticar problemas: %TEMP%\KeyViz.log</summary>
public static class Log
{
    private static readonly string FilePath = Path.Combine(Path.GetTempPath(), "KeyViz.log");

    public static void Write(string message)
    {
        try { File.AppendAllText(FilePath, $"{DateTime.Now:HH:mm:ss.fff} {message}{Environment.NewLine}"); }
        catch { /* no crítico */ }
    }
}
