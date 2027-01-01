using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ChatGate.Models;

namespace ChatGate.Services;

// Reads public YouTube live chat directly: resolve the live video from the handle, open the
// live_chat page for its continuation, then poll the innertube endpoint for messages.
public sealed partial class YouTubeService : IChatSource, IDisposable
{
    public string Platform => "youtube";

    private const double ChatRateWindow = 5.0;
    private const string UserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36";

    private readonly string _handle;
    private double _threshold;
    private string _bypassMember;
    private FilterSettings _filters;
    private readonly RateMeter _sharedRate;
    private bool _combined;

    private readonly HttpClient _http = new();
    private readonly ConcurrentQueue<DateTime> _msgTimes = new();
    private CancellationTokenSource _cts = new();
    private bool _disposed;
    private Thread? _chatThread;
    private Thread? _statsThread;

    public bool IsRunning { get; private set; }

    public event Action<string>? MessageReceived;
    public event Action<double, bool>? StatsUpdated;
    public event Action<string>? StatusChanged;
    public event Action? Disconnected;

    public YouTubeService(string handle, double threshold, string bypassMember, FilterSettings filters,
        RateMeter sharedRate, bool combined)
    {
        _handle = handle.Trim();
        _threshold = threshold;
        _bypassMember = bypassMember;
        _filters = filters;
        _sharedRate = sharedRate;
        _combined = combined;

        _http.DefaultRequestHeaders.Add("User-Agent", UserAgent);
        _http.DefaultRequestHeaders.Add("Accept-Language", "en-US,en;q=0.9");
    }

    /// <summary>Applies live setting changes without reconnecting (C12).</summary>
    public void UpdateSettings(double threshold, string bypassMember, FilterSettings filters, bool combined)
    {
        _threshold = threshold;
        _bypassMember = bypassMember;
        _filters = filters;
        _combined = combined;
    }

    public void Start()
    {
        if (IsRunning) return;
        _cts = new CancellationTokenSource();
        IsRunning = true;
        _statsThread = new Thread(StatsLoop) { IsBackground = true, Name = "YouTube-Stats" };
        _statsThread.Start();
        _chatThread = new Thread(Run) { IsBackground = true, Name = "YouTube-Chat" };
        _chatThread.Start();
    }

    public void Stop()
    {
        IsRunning = false;
        _cts.Cancel();
    }

    private void StatsLoop()
    {
        while (IsRunning && !_cts.IsCancellationRequested)
        {
            try { Thread.Sleep(1000); }
            catch (ThreadInterruptedException) { break; }

            double mps = CurrentMps(DateTime.UtcNow);
            StatsUpdated?.Invoke(mps, mps >= _threshold);
        }
    }

    // Combined mode filters every platform on one shared window; separate mode uses this source.
    internal double CurrentMps(DateTime now)
    {
        PruneOld(now);
        return _combined ? _sharedRate.Mps(now) : _msgTimes.Count / ChatRateWindow;
    }

    private void Run()
    {
        bool connected = false;

        try
        {
            StatusChanged?.Invoke("Resolving channel...");

            string? videoId = ResolveVideoId(_handle).GetAwaiter().GetResult();
            if (videoId is null)
            {
                // A channel that is not live is not a dropped connection: report once and stay
                // offline rather than entering the reconnect loop the way a socket failure does.
                IsRunning = false;
                StatusChanged?.Invoke("YOUTUBE UNAVAILABLE - No live stream found");
                return;
            }

            StatusChanged?.Invoke($"Connecting... ({videoId})");

            var chat = GetChatPage(videoId).GetAwaiter().GetResult();
            if (chat is null)
            {
                IsRunning = false;
                StatusChanged?.Invoke("YOUTUBE UNAVAILABLE - Chat is disabled on this stream");
                return;
            }

            connected = true;
            StatusChanged?.Invoke("Connected");

            var (key, version, continuation) = chat.Value;
            int delayMs = 5000;

            while (IsRunning && !_cts.IsCancellationRequested)
            {
                using (JsonDocument polled = PollAsync(key, version, continuation).GetAwaiter().GetResult())
                {
                    if (!Polled(polled.RootElement, ref continuation, ref delayMs)) break;
                }

                if (_cts.Token.WaitHandle.WaitOne(delayMs)) break;
            }
        }
        catch (OperationCanceledException)
        {
            // Stop() asked for this.
        }
        catch (Exception ex) when (!_cts.IsCancellationRequested)
        {
            StatusChanged?.Invoke($"Error: {ex.Message}");
        }
        finally
        {
            bool wasRunning = IsRunning;
            IsRunning = false;
            if (connected && wasRunning)
            {
                StatusChanged?.Invoke("Disconnected");
                Disconnected?.Invoke();
            }
        }
    }

    // Returns false when the poll carries no usable continuation, which ends the loop.
    private bool Polled(JsonElement root, ref string continuation, ref int delayMs)
    {
        if (!root.TryGetProperty("continuationContents", out var contents) ||
            !contents.TryGetProperty("liveChatContinuation", out var live))
            return false;

        if (live.TryGetProperty("actions", out var actions) && actions.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement action in actions.EnumerateArray())
                Dispatch(action);
        }

        bool next = false;
        if (live.TryGetProperty("continuations", out var continuations) &&
            continuations.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement entry in continuations.EnumerateArray())
            {
                foreach (string kind in ContinuationKinds)
                {
                    if (!entry.TryGetProperty(kind, out var data)) continue;
                    if (data.TryGetProperty("continuation", out var token) &&
                        token.GetString() is { Length: > 0 } value)
                    {
                        continuation = value;
                        next = true;
                    }
                    if (data.TryGetProperty("timeoutMs", out var timeout) &&
                        timeout.ValueKind == JsonValueKind.Number)
                    {
                        delayMs = timeout.GetInt32();
                    }
                }
            }
        }

        delayMs = Math.Clamp(delayMs, 1500, 15000);
        return next;
    }

    private void Dispatch(JsonElement action)
    {
        if (!action.TryGetProperty("addChatItemAction", out var add) ||
            !add.TryGetProperty("item", out var item) ||
            !item.TryGetProperty("liveChatTextMessageRenderer", out var renderer))
            return;

        string user = renderer.TryGetProperty("authorName", out var author) ? ReadText(author) : "";
        user = user.TrimStart('@');
        if (string.IsNullOrEmpty(user)) user = "Viewer";

        string text = renderer.TryGetProperty("message", out var message) ? ReadText(message) : "";
        if (string.IsNullOrWhiteSpace(text)) return;

        // Any badge (member, moderator, verified) means the handle bypass can apply.
        bool isMember = renderer.TryGetProperty("authorBadges", out var badges) &&
                        badges.ValueKind == JsonValueKind.Array && badges.GetArrayLength() > 0;

        var now = DateTime.UtcNow;
        _msgTimes.Enqueue(now);
        _sharedRate.Record(now);
        double mps = CurrentMps(now);

        if (!ShouldShow(user, text, isMember, mps)) return;

        string color = ChatMessage.GetUserColor(user);
        string member = isMember ? "<span style='color:#2ba640;font-weight:bold'>[M]</span> " : "";
        MessageReceived?.Invoke(
            "<span style='color:#FF0000;font-weight:bold'>[YT]</span> " + member +
            $"<span style='color:{color}'><b>{WebUtility.HtmlEncode(user)}</b></span>: " +
            WebUtility.HtmlEncode(text));
    }

    // Text is either {simpleText} or {runs:[{text:...}]}, depending on the field.
    private static string ReadText(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.String) return element.GetString() ?? "";

        if (element.TryGetProperty("simpleText", out var simple))
            return simple.GetString() ?? "";

        if (!element.TryGetProperty("runs", out var runs) || runs.ValueKind != JsonValueKind.Array)
            return "";

        var text = new StringBuilder();
        foreach (JsonElement run in runs.EnumerateArray())
        {
            if (run.TryGetProperty("text", out var part))
                text.Append(part.GetString());
        }
        return text.ToString();
    }

    private void PruneOld(DateTime now)
    {
        while (_msgTimes.TryPeek(out var oldest) && (now - oldest).TotalSeconds > ChatRateWindow)
            _msgTimes.TryDequeue(out _);
    }

    internal bool ShouldShow(string user, string msg, bool isMember, double mps)
    {
        // Snapshot the live settings so one message is not filtered by a half-applied change.
        FilterSettings filters = _filters;
        string bypassMember = _bypassMember;
        bool isFiltering = mps >= _threshold;

        MessageFilter.Decision decision = MessageFilter.CheckUserAndWords(user, msg, filters, isFiltering);
        if (decision != MessageFilter.Decision.None) return decision == MessageFilter.Decision.Show;

        // A member set to Never stays hidden even when the message is a question,
        // the way Twitch and Kick already decide it.
        if (isMember)
        {
            if (bypassMember == "Always") return true;
            if (bypassMember == "Never") return false;
        }

        if (!isFiltering) return true;

        return MessageFilter.AllowsQuestionOrLength(msg, filters);
    }

    private async Task<string?> ResolveVideoId(string input)
    {
        string value = input.Trim().TrimStart('@');
        if (value.Length == 0) return null;

        if (VideoIdPattern().IsMatch(value)) return value;

        Match watch = WatchPattern().Match(value);
        if (watch.Success) return watch.Groups[1].Value;

        foreach (string url in new[]
        {
            $"https://www.youtube.com/@{value}/live",
            $"https://www.youtube.com/c/{value}/live",
            $"https://www.youtube.com/user/{value}/live",
        })
        {
            if (await TryLiveVideoId(url) is { } id) return id;
        }

        return null;
    }

    // /@handle/live answers 200 either way: the live watch page carries "isLive":true, while
    // an offline channel returns a channel page full of other video ids.
    private async Task<string?> TryLiveVideoId(string url)
    {
        try
        {
            using HttpResponseMessage response = await _http.GetAsync(url, _cts.Token);
            if (!response.IsSuccessStatusCode) return null;

            string html = await response.Content.ReadAsStringAsync(_cts.Token);
            if (!LivePattern().IsMatch(html)) return null;

            Match video = VideoIdInPagePattern().Match(html);
            return video.Success ? video.Groups[1].Value : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    private async Task<(string Key, string Version, string Continuation)?> GetChatPage(string videoId)
    {
        string html = await _http.GetStringAsync(
            $"https://www.youtube.com/live_chat?is_popout=1&v={videoId}", _cts.Token);

        Match key = ApiKeyPattern().Match(html);
        Match version = ClientVersionPattern().Match(html);
        Match continuation = ContinuationPattern().Match(html);
        if (!key.Success || !version.Success || !continuation.Success) return null;

        return (key.Groups[1].Value, version.Groups[1].Value, continuation.Groups[1].Value);
    }

    private async Task<JsonDocument> PollAsync(string key, string version, string continuation)
    {
        string body = JsonSerializer.Serialize(new
        {
            context = new
            {
                client = new
                {
                    clientName = "WEB",
                    clientVersion = version,
                    hl = "en",
                    gl = "US",
                },
            },
            continuation,
            isCommunityTabSelected = false,
        });

        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        using HttpResponseMessage response = await _http.PostAsync(
            $"https://www.youtube.com/youtubei/v1/live_chat/get_live_chat?key={key}", content, _cts.Token);
        response.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(_cts.Token));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();

        // Both loops still read the token, so wait for them to exit before disposing
        // the source rather than throwing ObjectDisposedException at shutdown.
        try { _chatThread?.Join(2000); } catch { }
        try { _statsThread?.Join(2000); } catch { }
        _cts.Dispose();
        _http.Dispose();
    }

    private static readonly string[] ContinuationKinds =
        ["invalidationContinuationData", "timedContinuationData", "reloadContinuationData"];

    [GeneratedRegex(@"^[a-zA-Z0-9_-]{11}$")]
    private static partial Regex VideoIdPattern();

    [GeneratedRegex(@"(?:v=|youtu\.be/)([a-zA-Z0-9_-]{11})")]
    private static partial Regex WatchPattern();

    [GeneratedRegex(@"""isLive""\s*:\s*true")]
    private static partial Regex LivePattern();

    [GeneratedRegex(@"""videoId""\s*:\s*""([a-zA-Z0-9_-]{11})""")]
    private static partial Regex VideoIdInPagePattern();

    [GeneratedRegex(@"""INNERTUBE_API_KEY"":""([^""]+)""")]
    private static partial Regex ApiKeyPattern();

    [GeneratedRegex(@"""INNERTUBE_CLIENT_VERSION"":""([^""]+)""")]
    private static partial Regex ClientVersionPattern();

    [GeneratedRegex(@"""continuation"":""([^""]+)""")]
    private static partial Regex ContinuationPattern();
}
