using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ChatGate.Models;

namespace ChatGate.Services;

public sealed class KickService : IChatSource, IDisposable
{
    public string Platform => "kick";

    private const string PusherKey = "32cbd69e4b950bf97679";
    private const string PusherHost = "ws-us2.pusher.com";
    private const double ChatRateWindow = 5.0;
    private const string UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36";
    private static readonly Regex EmotePattern = new(@"\[emote:(\d+):([^\]]+)\]", RegexOptions.Compiled);

    public event Action<string>? MessageReceived;
    public event Action<double, bool>? StatsUpdated;
    public event Action<string>? StatusChanged;
    public event Action? Disconnected;

    private readonly string _channel;
    private double _threshold;
    private string _bypassMember;
    private FilterSettings _filters;
    private readonly RateMeter _sharedRate;
    private bool _combined;

    public bool IsRunning { get; private set; }

    private readonly ConcurrentQueue<DateTime> _msgTimes = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly HttpClient _http;

    private int? _chatroomId;
    private WebSocket? _ws;
    private bool _disposed;
    private Thread? _tickThread;
    private Thread? _runThread;

    public KickService(string channel, double threshold, string bypassMember, FilterSettings filters,
        RateMeter sharedRate, bool combined)
    {
        _channel = channel.Trim().ToLowerInvariant();
        _threshold = threshold;
        _bypassMember = bypassMember;
        _filters = filters;
        _sharedRate = sharedRate;
        _combined = combined;

        _http = new HttpClient();
        _http.DefaultRequestHeaders.Add("User-Agent", UserAgent);
        _http.DefaultRequestHeaders.Add("Accept", "application/json");
        _http.DefaultRequestHeaders.Add("Referer", $"https://kick.com/{_channel}");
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
        IsRunning = true;
        _tickThread = new Thread(TickLoop) { IsBackground = true, Name = "Kick-Tick" };
        _tickThread.Start();
        _runThread = new Thread(Run) { IsBackground = true, Name = "Kick-WS" };
        _runThread.Start();
    }

    public void Stop()
    {
        IsRunning = false;
        _cts.Cancel();
        try { _ws?.Abort(); } catch { /* already closed */ }
    }

    private void TickLoop()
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
        while (_msgTimes.TryPeek(out var oldest) && (now - oldest).TotalSeconds > ChatRateWindow)
            _msgTimes.TryDequeue(out _);

        return _combined ? _sharedRate.Mps(now) : _msgTimes.Count / ChatRateWindow;
    }

    private void Run()
    {
        try
        {
            StatusChanged?.Invoke("Connecting...");
            _chatroomId = GetChatroomId(_channel).GetAwaiter().GetResult();
            if (_chatroomId is null)
            {
                // A channel that cannot be found is a configuration problem, not a dropped
                // connection: report it once and stay offline until the user reconnects.
                IsRunning = false;
                StatusChanged?.Invoke("KICK UNAVAILABLE - Could not find channel");
                return;
            }

            string wsUrl = $"wss://{PusherHost}:443/app/{PusherKey}?protocol=7&client=js&version=7.0.0&flash=false";
            ConnectWebSocket(wsUrl).GetAwaiter().GetResult();
        }
        catch (Exception ex) when (!_cts.IsCancellationRequested)
        {
            StatusChanged?.Invoke($"KICK UNAVAILABLE - {ex.Message}");
        }
        finally
        {
            // Only a socket that actually opened schedules a reconnect. A failed channel lookup
            // has already cleared IsRunning, and a user stop is no longer running either.
            if (IsRunning && !_cts.IsCancellationRequested)
                Disconnected?.Invoke();
        }
    }

    // Failures are reported once by Run, so nothing here writes debug text to the status label.
    private async Task<int?> GetChatroomId(string channel)
    {
        try
        {
            using var resp = await _http.GetAsync($"https://kick.com/api/v2/channels/{channel}");
            if (resp.IsSuccessStatusCode &&
                JsonDocument.Parse(await resp.Content.ReadAsStringAsync()) is { } doc)
            {
                using (doc)
                {
                    if (doc.RootElement.TryGetProperty("chatroom", out var room) &&
                        room.ValueKind == JsonValueKind.Object &&
                        room.TryGetProperty("id", out var id) &&
                        id.TryGetInt32(out int parsed))
                        return parsed;
                }
            }

            // A channel payload can arrive without its chatroom, so the chatroom endpoint
            // is the fallback that still answers with the id.
            using var fallback = await _http.GetAsync($"https://kick.com/api/v2/channels/{channel}/chatroom");
            if (!fallback.IsSuccessStatusCode) return null;

            using var fallbackDoc = JsonDocument.Parse(await fallback.Content.ReadAsStringAsync());
            return fallbackDoc.RootElement.TryGetProperty("id", out var roomId) &&
                   roomId.TryGetInt32(out int value)
                ? value
                : null;
        }
        catch
        {
            return null;
        }
    }

    private async Task ConnectWebSocket(string url)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
        using var clientWebSocket = new ClientWebSocket();
        await clientWebSocket.ConnectAsync(new Uri(url), cts.Token);
        _ws = clientWebSocket;

        try
        {
            StatusChanged?.Invoke("Connected to Pusher");

            // Subscribing must complete before the receive loop starts, and a failed send
            // is a connection failure rather than a reason to report "connected".
            await SendSubscribeMessages(cts.Token);

            // Await the receive loop itself: it only completes when the socket dies or we stop.
            await ReceiveLoop(cts.Token);
        }
        finally
        {
            _ws = null;
        }
    }

    private async Task SendSubscribeMessages(CancellationToken ct)
    {
        if (_chatroomId is null) return;

        string[] channels = [$"chatrooms.{_chatroomId}.v2", $"chatroom_{_chatroomId}"];
        foreach (var ch in channels)
        {
            var sub = new { @event = "pusher:subscribe", data = new { channel = ch } };
            var json = JsonSerializer.Serialize(sub);
            var bytes = Encoding.UTF8.GetBytes(json);
            await _ws!.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, ct);
        }
    }

    private async Task ReceiveLoop(CancellationToken ct)
    {
        var buffer = new byte[8192];
        var sb = new StringBuilder();

        try
        {
            while (!ct.IsCancellationRequested)
            {
                var ws = _ws;
                if (ws is null || ws.State != WebSocketState.Open) return;

                sb.Clear();
                WebSocketReceiveResult result;
                do
                {
                    result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
                    if (result.MessageType == WebSocketMessageType.Close)
                        return;
                    sb.Append(Encoding.UTF8.GetString(buffer, 0, result.Count));
                } while (!result.EndOfMessage);

                HandleMessage(sb.ToString());
            }
        }
        catch (OperationCanceledException) { }
        catch (WebSocketException) { }
        catch (ObjectDisposedException) { }
    }

    private void SendPong()
    {
        var ws = _ws;
        if (ws is null || ws.State != WebSocketState.Open) return;

        try
        {
            var bytes = Encoding.UTF8.GetBytes("""{"event":"pusher:pong","data":{}}""");
            ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, CancellationToken.None)
                .GetAwaiter().GetResult();
        }
        catch { }
    }

    private void HandleMessage(string raw)
    {
        try
        {
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            var evt = root.TryGetProperty("event", out var ev) ? ev.GetString() : null;

            // Pusher closes a socket that stops answering its heartbeat.
            if (evt == "pusher:ping")
            {
                SendPong();
                return;
            }

            if (evt == "pusher:error")
            {
                string detail = root.TryGetProperty("data", out var errEl) &&
                                errEl.ValueKind == JsonValueKind.Object &&
                                errEl.TryGetProperty("message", out var msgEl)
                    ? msgEl.GetString() ?? "Pusher rejected the connection"
                    : "Pusher rejected the connection";
                StatusChanged?.Invoke($"KICK ERROR - {detail}");
                return;
            }

            if (evt is "pusher:subscription_succeeded" or "pusher_internal:subscription_succeeded")
            {
                StatusChanged?.Invoke($"Connected to {_channel}");
                return;
            }

            if (evt is not ("App\\Events\\ChatMessageSentEvent" or "App\\Events\\ChatMessageEvent"))
                return;

            var channel = root.TryGetProperty("channel", out var ch) ? ch.GetString() : "";
            if (_chatroomId is null) return;
            if (!channel.Contains($"chatrooms.{_chatroomId}") && !channel.Contains($"chatroom_{_chatroomId}"))
                return;

            if (!root.TryGetProperty("data", out var dataEl))
                return;

            JsonElement msgData;
            if (dataEl.ValueKind == JsonValueKind.String)
            {
                var inner = dataEl.GetString() ?? "{}";
                using var innerDoc = JsonDocument.Parse(inner);
                msgData = innerDoc.RootElement.Clone();
            }
            else
            {
                msgData = dataEl;
            }

            var sender = msgData.TryGetProperty("sender", out var s) ? s : default;
            var user = sender.ValueKind == JsonValueKind.Object && sender.TryGetProperty("username", out var u)
                ? u.GetString() ?? "Unknown"
                : "Unknown";
            var content = msgData.TryGetProperty("content", out var c) ? c.GetString() ?? "" : "";
            var isVerified = sender.ValueKind == JsonValueKind.Object && sender.TryGetProperty("is_verified", out var v) && v.GetBoolean();

            content = FormatEmotes(content);

            if (string.IsNullOrEmpty(content)) return;

            var now = DateTime.UtcNow;
            _msgTimes.Enqueue(now);
            _sharedRate.Record(now);
            double mps = CurrentMps(now);

            if (!ShouldShow(user, content, isVerified, mps)) return;

            string color = ChatMessage.GetUserColor(user);
            string subscriber = IsSubscriber(sender)
                ? "<span style='background-color:#00D08422;border-left:3px solid #00D084;padding:0 4px;margin-right:4px;'>SUB</span> "
                : "";
            var html = $"""
                <span style='color:#00D084;font-weight:bold'>[KICK]</span> {subscriber}<span style='color:{color}'><b>{user}</b></span>: {content}
                """;
            MessageReceived?.Invoke(html);
        }
        catch (JsonException) { }
        catch (Exception ex)
        {
            StatusChanged?.Invoke($"Msg error: {ex.Message}");
        }
    }

    internal bool ShouldShow(string user, string msg, bool isVerified, double mps)
    {
        // Snapshot the live settings so one message is not filtered by a half-applied change.
        var f = _filters;
        string bypassMember = _bypassMember;
        double threshold = _threshold;

        bool isFiltering = mps >= threshold;

        MessageFilter.Decision decision = MessageFilter.CheckUserAndWords(user, msg, f, isFiltering);
        if (decision != MessageFilter.Decision.None) return decision == MessageFilter.Decision.Show;

        // A member set to Never (or Always) decides before the question and length
        // exceptions, the way Twitch does it, so ":)" from a Never member stays hidden.
        if (isVerified)
        {
            if (bypassMember == "Always") return true;
            if (bypassMember == "Never") return false;
        }

        if (isFiltering && MessageFilter.AllowsQuestionOrLength(msg, f)) return true;
        return !isFiltering;
    }

    /// <summary>Kick sends emotes as [emote:id:name]; the overlay shows the image.</summary>
    internal static string FormatEmotes(string content) =>
        EmotePattern.Replace(content, m =>
            $"<img src='https://files.kick.com/emotes/{m.Groups[1].Value}/fullsize' " +
            $"alt='{System.Net.WebUtility.HtmlEncode(m.Groups[2].Value)}' width='24' height='24' " +
            "style='vertical-align:middle;'> ");

    // Kick puts the channel's subscriber badge in the sender's identity.
    internal static bool IsSubscriber(JsonElement sender)
    {
        if (sender.ValueKind != JsonValueKind.Object) return false;
        if (!sender.TryGetProperty("identity", out var identity) ||
            identity.ValueKind != JsonValueKind.Object) return false;
        if (!identity.TryGetProperty("badges", out var badges) ||
            badges.ValueKind != JsonValueKind.Array) return false;

        foreach (JsonElement badge in badges.EnumerateArray())
        {
            if (badge.ValueKind == JsonValueKind.Object &&
                badge.TryGetProperty("type", out var type) &&
                string.Equals(type.GetString(), "subscriber", StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _cts.Cancel();

        // Both workers still read the token, so let them exit before disposing it.
        try { _tickThread?.Join(2000); } catch { }
        try { _runThread?.Join(2000); } catch { }
        try { _ws?.Dispose(); } catch { }
        _http.Dispose();
        _cts.Dispose();
    }
}
