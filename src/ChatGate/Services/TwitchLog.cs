namespace ChatGate.Services;

internal static class TwitchLog
{
    private const long MaxBytes = 5 * 1024 * 1024;
    private const int KeepFiles = 3;

    private static readonly string LogFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ChatGate", "debug.log");
    private static readonly object Sync = new();

    public static void Write(string message) => Write("Twitch", message);

    public static void Write(string tag, string message)
    {
        try
        {
            lock (Sync)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogFile)!);
                Rotate();
                File.AppendAllText(LogFile, $"[{DateTime.Now:HH:mm:ss.fff}] [{tag}] {message}\n");
            }
        }
        catch
        {
            // Diagnostics must never take the app down.
        }
    }

    // debug.log -> debug.1.log -> debug.2.log -> debug.3.log; the oldest is dropped.
    private static void Rotate()
    {
        var info = new FileInfo(LogFile);
        if (!info.Exists || info.Length < MaxBytes) return;

        for (int i = KeepFiles; i >= 1; i--)
        {
            string older = $"{LogFile}.{i}";
            string newer = i == 1 ? LogFile : $"{LogFile}.{i - 1}";
            if (!File.Exists(newer)) continue;
            try { File.Move(newer, older, overwrite: true); } catch { }
        }
    }
}
