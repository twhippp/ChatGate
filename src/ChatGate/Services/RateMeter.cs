using System.Collections.Concurrent;

namespace ChatGate.Services;

// A sliding five-second window of chat messages. Twitch, Kick and YouTube share one
// instance so "Combined MPS" filters on the same speed it shows in the header.
public sealed class RateMeter
{
    public const double WindowSeconds = 5.0;

    private readonly ConcurrentQueue<DateTime> _times = new();

    public void Record(DateTime now)
    {
        _times.Enqueue(now);
        Prune(now);
    }

    public double Mps(DateTime now)
    {
        Prune(now);
        return _times.Count / WindowSeconds;
    }

    public void Reset()
    {
        while (_times.TryDequeue(out _)) { }
    }

    private void Prune(DateTime now)
    {
        while (_times.TryPeek(out DateTime oldest) && (now - oldest).TotalSeconds > WindowSeconds)
            _times.TryDequeue(out _);
    }
}
