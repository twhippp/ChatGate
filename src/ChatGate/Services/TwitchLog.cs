namespace ChatGate.Services;

internal static class TwitchLog
{
    private static readonly string LogFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ChatGate", "debug.log");
    private static readonly object Sync = new();

    public static void Write(string message)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogFile)!);
            lock (Sync)
                File.AppendAllText(LogFile, $"[{DateTime.Now:HH:mm:ss.fff}] [Twitch] {message}\n");
        }
        catch
        {
            // Diagnostics must never take the app down.
        }
    }
}
