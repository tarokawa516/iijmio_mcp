using System.Diagnostics;
using System.Globalization;

namespace IijmioMcp.Desktop;

internal sealed class LocalErrorLog(string directory, bool demo)
{
    private const int RotateAtBytes = 256 * 1024;
    private readonly string path = Path.Combine(directory, demo ? "demo-errors.log" : "errors.log");

    // Callers pass only application-defined operations and result codes.
    public bool TryWrite(string operation, string code)
    {
        try
        {
            Directory.CreateDirectory(directory);
            var current = new FileInfo(path);
            if (current.Exists && current.Length >= RotateAtBytes)
                File.Move(path, Path.ChangeExtension(path, ".previous.log"), overwrite: true);

            var timestamp = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture);
            File.AppendAllText(path, $"{timestamp}\t{operation}\t{code}{Environment.NewLine}");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public void Open()
    {
        Directory.CreateDirectory(directory);
        using (File.Open(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
        {
        }
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "notepad.exe")) { UseShellExecute = false };
        start.ArgumentList.Add(path);
        using var process = Process.Start(start);
    }
}
