using System.Text.Json;
using System.Text.RegularExpressions;

namespace ChatGate.Services;

// Twitch sends a watch-streak notice only to the viewer who earned it, so an
// anonymous chat connection never sees one. ChatGate counts its own streaks
// instead: a viewer who chats in consecutive streams builds a streak, and a
// viewer who misses a stream starts again at 1.
public sealed class WatchStreakService
{
    // A reconnect inside this window belongs to the same broadcast: the app can
    // restart mid-stream without splitting the streak data in two.
    public static readonly TimeSpan SameStreamGap = TimeSpan.FromMinutes(30);

    private static readonly TimeSpan SaveInterval = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan ViewerRetention = TimeSpan.FromDays(400);

    private static readonly Regex ChatUserRegex = new(
        @"<b>([^<]+)</b></span>: ", RegexOptions.Compiled);

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly object _lock = new();
    private readonly string _file;
    private readonly Func<DateTime> _now;

    private StreakFile _data;
    // Attendance saves are throttled, but the first message of a stream is written
    // at once so a crash cannot lose the viewer's count.
    private DateTime _lastAttendanceSaveUtc = DateTime.MinValue;

    public WatchStreakService(string? filePath = null, Func<DateTime>? now = null)
    {
        _file = filePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "ChatGate", "watch-streaks.json");
        _now = now ?? (() => DateTime.UtcNow);
        _data = Load(_file);
    }

    public string FilePath => _file;

    // Called when Twitch connects. A reconnect inside the gap keeps the number;
    // anything later is a new stream, so the viewers who did not come back reset.
    public int BeginStream(string channel)
    {
        channel = Key(channel);
        if (channel.Length == 0) return 0;

        lock (_lock)
        {
            DateTime now = _now();
            ChannelStreak state = Channel(channel);

            bool sameStream = state.IsLive &&
                              state.LastActivityUtc is { } last &&
                              now - last < SameStreamGap;
            if (sameStream)
            {
                state.LastActivityUtc = now;
                return state.StreamNumber;
            }

            state.StreamNumber = Math.Max(1, state.StreamNumber + 1);
            state.IsLive = true;
            state.StreamStartedUtc = now;
            state.StreamEndedUtc = null;
            state.LastActivityUtc = now;
            Save();
            return state.StreamNumber;
        }
    }

    public void EndStream(string channel)
    {
        channel = Key(channel);
        if (channel.Length == 0) return;

        lock (_lock)
        {
            if (!_data.Channels.TryGetValue(channel, out ChannelStreak? state) || !state.IsLive)
                return;

            DateTime now = _now();
            state.IsLive = false;
            state.StreamEndedUtc = now;
            state.LastActivityUtc = now;
            Save();
        }
    }

    public int RecordAttendance(string channel, string user)
    {
        channel = Key(channel);
        user = (user ?? "").Trim();
        if (channel.Length == 0 || user.Length == 0) return 0;

        lock (_lock)
        {
            DateTime now = _now();
            ChannelStreak state = Channel(channel);

            // No open stream, or a stream that ended long ago: this chat message
            // belongs to a new broadcast.
            if (!state.IsLive || (state.LastActivityUtc is { } last && now - last >= SameStreamGap))
            {
                if (BeginStream(channel) == 0) return 0;
                state = Channel(channel);
            }

            state.LastActivityUtc = now;

            if (!state.Viewers.TryGetValue(user, out ViewerStreak? viewer))
            {
                viewer = new ViewerStreak { Name = user };
                state.Viewers[user] = viewer;
            }

            // Already counted in this stream (a repeat message or a reconnect).
            if (viewer.LastStream == state.StreamNumber)
                return viewer.Streak;

            viewer.Streak = viewer.LastStream == state.StreamNumber - 1 ? viewer.Streak + 1 : 1;
            viewer.LastStream = state.StreamNumber;
            viewer.TotalStreams++;
            viewer.Name = user;
            viewer.LastSeenUtc = now;
            viewer.Best = Math.Max(viewer.Best, viewer.Streak);

            MaybeSave(now);
            return viewer.Streak;
        }
    }

    // Twitch posts a shared streak in chat, so that value is the real one and it
    // replaces the local count. The local counter only fills the gap for viewers
    // who never share.
    public void SyncSharedStreak(string channel, string user, int streak)
    {
        channel = Key(channel);
        user = (user ?? "").Trim();
        if (channel.Length == 0 || user.Length == 0 || streak <= 0) return;

        lock (_lock)
        {
            DateTime now = _now();
            ChannelStreak state = Channel(channel);
            if (!state.IsLive)
            {
                BeginStream(channel);
                state = Channel(channel);
            }

            state.LastActivityUtc = now;
            if (!state.Viewers.TryGetValue(user, out ViewerStreak? viewer))
            {
                viewer = new ViewerStreak { Name = user };
                state.Viewers[user] = viewer;
            }

            viewer.Streak = streak;
            viewer.Best = Math.Max(viewer.Best, streak);
            viewer.LastStream = state.StreamNumber;
            viewer.LastSeenUtc = now;
            viewer.Name = user;
            Save();
        }
    }

    public int CurrentStreak(string channel, string user)
    {
        channel = Key(channel);
        lock (_lock)
        {
            if (!_data.Channels.TryGetValue(channel, out ChannelStreak? state))
                return 0;
            return state.Viewers.TryGetValue((user ?? "").Trim(), out ViewerStreak? viewer)
                ? viewer.Streak
                : 0;
        }
    }

    public void Flush()
    {
        lock (_lock) { Save(); _lastAttendanceSaveUtc = _now(); }
    }

    // The username of a formatted chat line, not of an event banner.
    public static bool TryGetChatUser(string html, out string user)
    {
        user = "";
        if (string.IsNullOrEmpty(html)) return false;
        Match match = ChatUserRegex.Match(html);
        if (!match.Success) return false;
        user = match.Groups[1].Value;
        return user.Length > 0;
    }

    // Fallback marker for a viewer who has not shared a streak in chat. A shared
    // streak (TwitchWatchStreak) is the real value and always wins; SyncSharedStreak
    // writes it here first, so both numbers agree.
    // One stream in a row is not a streak, so the marker starts at two.
    public static string DecorateChatLine(string html, int streak)
    {
        if (streak < 2 || string.IsNullOrEmpty(html)) return html;

        int at = html.IndexOf("</b></span>: ", StringComparison.Ordinal);
        if (at < 0) return html;

        string marker = $" <span style='background-color:#ff8c0022; border-left:2px solid #ff8c00; " +
                        $"padding:1px 4px; font-size:12px; color:#ff8c00;'>\U0001f525 {streak} streams</span>";
        return html.Insert(at + 4, marker);
    }

    private ChannelStreak Channel(string channel)
    {
        if (!_data.Channels.TryGetValue(channel, out ChannelStreak? state))
        {
            state = new ChannelStreak();
            _data.Channels[channel] = state;
        }
        return state;
    }

    private void MaybeSave(DateTime now)
    {
        if (now - _lastAttendanceSaveUtc < SaveInterval) return;
        _lastAttendanceSaveUtc = now;
        Save();
    }

    private void Save()
    {
        try
        {
            Prune(_now());
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllText(_file, JsonSerializer.Serialize(_data, Json));
        }
        catch
        {
            // A streak file that cannot be written must not break chat.
        }
    }

    private void Prune(DateTime now)
    {
        foreach (ChannelStreak state in _data.Channels.Values)
        {
            if (state.Viewers.Count <= 5000) continue;

            List<string> stale = state.Viewers
                .Where(kv => now - kv.Value.LastSeenUtc > ViewerRetention)
                .Select(kv => kv.Key)
                .ToList();

            foreach (string name in stale) state.Viewers.Remove(name);
        }
    }

    private static StreakFile Load(string file)
    {
        try
        {
            if (File.Exists(file) &&
                JsonSerializer.Deserialize<StreakFile>(File.ReadAllText(file), Json) is { } loaded)
            {
                // Dictionary comparers are not part of the JSON.
                loaded.Channels = new Dictionary<string, ChannelStreak>(
                    loaded.Channels, StringComparer.OrdinalIgnoreCase);
                foreach (ChannelStreak state in loaded.Channels.Values)
                {
                    state.Viewers = new Dictionary<string, ViewerStreak>(
                        state.Viewers, StringComparer.OrdinalIgnoreCase);
                }
                return loaded;
            }
        }
        catch
        {
            // A corrupt file starts over rather than blocking the app.
        }

        return new StreakFile();
    }

    private static string Key(string channel) => (channel ?? "").Trim().ToLowerInvariant();
}

public sealed class StreakFile
{
    public Dictionary<string, ChannelStreak> Channels { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);
}

public sealed class ChannelStreak
{
    public int StreamNumber { get; set; }
    public bool IsLive { get; set; }
    public DateTime? StreamStartedUtc { get; set; }
    public DateTime? StreamEndedUtc { get; set; }
    public DateTime? LastActivityUtc { get; set; }
    public Dictionary<string, ViewerStreak> Viewers { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);
}

public sealed class ViewerStreak
{
    public string? Name { get; set; }
    public int Streak { get; set; }
    public int Best { get; set; }
    public int LastStream { get; set; }
    public int TotalStreams { get; set; }
    public DateTime LastSeenUtc { get; set; }
}
