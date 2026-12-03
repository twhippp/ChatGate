namespace ChatGate.Services;

// One lifecycle and event shape for every chat source, so the window starts, stops and
// routes Twitch, Kick and YouTube the same way instead of three ad-hoc shapes.
public interface IChatSource
{
    string Platform { get; }
    bool IsRunning { get; }

    event Action<string>? MessageReceived;
    event Action<double, bool>? StatsUpdated;
    event Action<string>? StatusChanged;
    event Action? Disconnected;

    void Start();
    void Stop();
}
