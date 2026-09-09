using System.Collections.Concurrent;
using System.Speech.Synthesis;

namespace ChatGate.Services;

public class TTSService : IDisposable
{
    private readonly SpeechSynthesizer _synth;
    private readonly Thread _workerThread;
    private readonly BlockingCollection<(string Username, string Message)> _queue = new();
    private volatile bool _isRunning = true;

    public int MinWords { get; set; } = 1;
    public HashSet<string> Blacklist { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> Nicknames { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public bool Enabled { get; set; }

    public TTSService()
    {
        _synth = new SpeechSynthesizer();
        _synth.Rate = 0;
        _synth.Volume = 100;

        _workerThread = new Thread(ProcessQueue) { IsBackground = true };
        _workerThread.Start();
    }

    public void Enqueue(string username, string message)
    {
        if (!Enabled) return;
        if (Blacklist.Contains(username)) return;
        if (message.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length < MinWords) return;

        string spoken = Nicknames.TryGetValue(username, out string? nick) ? nick : username;
        _queue.Add((spoken, message));
    }

    private void ProcessQueue()
    {
        foreach (var (username, message) in _queue.GetConsumingEnumerable())
        {
            try
            {
                string text = $"{username} said, {message}";
                _synth.Speak(text);
            }
            catch { }
        }
    }

    public void Stop()
    {
        _isRunning = false;
        _queue.CompleteAdding();
    }

    public void Dispose()
    {
        Stop();
        _synth.Dispose();
    }
}
