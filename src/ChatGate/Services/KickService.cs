using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ChatGate.Models;

namespace ChatGate.Services;

public sealed class KickService : IDisposable
{
    private const string PusherKey = "32cbd69e4b950bf97679";
    private const string PusherHost = "ws-us2.pusher.com";
    private const double ChatRateWindow = 5.0;
    private const string UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36";
    private static readonly Regex EmotePattern = new(@"\[emote:(\d+):([^\]]+)\]", RegexOptions.Compiled);
    private static readonly Regex WordTokenPattern = new(@"\b\w+\b", RegexOptions.Compiled);
    private static readonly HashSet<string> QuestionWords =
    [
        "who", "what", "when", "where", "why", "how",
        "is", "are", "do", "does", "did", "can", "could", "would", "will", "should"
    ];

    public event Action<string>? MessageReceived;
    public event Action<double, bool>? StatsUpdated;
    public event Action<string>? StatusChanged;
    public event Action? Disconnected;

    private readonly string _channel;
    private double _threshold;
    private readonly string _bypassMember;
    private readonly FilterSettings _filters;

    public double Threshold { get => _threshold; set => _threshold = value; }
    public bool IsRunning { get; private set; }

    private readonly ConcurrentQueue<DateTime> _msgTimes = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly HttpClient _http;

    private int? _chatroomId;
    private WebSocket? _ws;
    private Thread? _wsThread;
    private Thread? _tickThread;
    private bool _disposed;

    public KickService(string channel, double threshold, string bypassMember, FilterSettings filters)
    {
        _channel = channel.Trim().ToLowerInvariant();
        _threshold = threshold;
        _bypassMember = bypassMember;
        _filters = filters;

        _http = new HttpClient();
        _http.DefaultRequestHeaders.Add("User-Agent", UserAgent);
        _http.DefaultRequestHeaders.Add("Accept", "application/json");
        _http.DefaultRequestHeaders.Add("Referer", $"https://kick.com/{_channel}");
    }

    public void Start()
    {
        if (IsRunning) return;
        IsRunning = true;
        _tickThread = new Thread(TickLoop) { IsBackground = true, Name = "Kick-Tick" };
        _tickThread.Start();

        _wsThread = new Thread(Run) { IsBackground = true, Name = "Kick-WS" };
        _wsThread.Start();
    }

    public void Stop()
    {
        IsRunning = false;
        _cts.Cancel();
        try { _ws?.CloseAsync(WebSocketCloseStatus.NormalClosure, "Stopped", CancellationToken.None).Wait(1000); }
        catch { /* ignore */ }
    }

    private void TickLoop()
    {
        while (!_cts.IsCancellationRequested)
        {
            try { Thread.Sleep(1000); }
            catch (ThreadInterruptedException) { break; }

            var now = DateTime.UtcNow;
            while (_msgTimes.TryPeek(out var oldest) && (now - oldest).TotalSeconds > ChatRateWindow)
                _msgTimes.TryDequeue(out _);

            double mps = _msgTimes.Count / ChatRateWindow;
            StatsUpdated?.Invoke(mps, mps >= _threshold);
        }
    }

    private void Run()
    {
        try
        {
            StatusChanged?.Invoke("Connecting...");
            _chatroomId = GetChatroomId(_channel).GetAwaiter().GetResult();
            if (_chatroomId is null)
            {
                StatusChanged?.Invoke("KICK UNAVAILABLE - Could not find channel");
                return;
            }

            string wsUrl = $"wss://{PusherHost}:443/app/{PusherKey}?protocol=7&client=js&version=7.0.0&flash=false";
            StatusChanged?.Invoke($"Connecting to {_channel}...");

            ConnectWebSocket(wsUrl).GetAwaiter().GetResult();
        }
        catch (Exception ex) when (!_cts.IsCancellationRequested)
        {
            StatusChanged?.Invoke($"KICK UNAVAILABLE - {ex.Message}");
        }
    }

    private async Task<int?> GetChatroomId(string channel)
    {
        try
        {
            StatusChanged?.Invoke($"Looking up chatroom for {channel}...");
            using var resp = await _http.GetAsync($"https://kick.com/api/v2/channels/{channel}");
            StatusChanged?.Invoke($"API response: {(int)resp.StatusCode}");

            if (!resp.IsSuccessStatusCode)
            {
                var body = await resp.Content.ReadAsStringAsync();
                StatusChanged?.Invoke($"Error: {(int)resp.StatusCode} - {body[..Math.Min(100, body.Length)]}");
                return null;
            }

            var json = await resp.Content.ReadFromJsonAsync<JsonElement>();
            var chatroom = json.GetProperty("chatroom");
            var id = chatroom.GetProperty("id").GetInt32();
            StatusChanged?.Invoke($"Found chatroom ID: {id}");
            return id;
        }
        catch (Exception ex)
        {
            StatusChanged?.Invoke($"Error: {ex.Message}");
            return null;
        }
    }

    private async Task ConnectWebSocket(string url)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
        var clientWebSocket = new ClientWebSocket();
        await clientWebSocket.ConnectAsync(new Uri(url), cts.Token);
        _ws = clientWebSocket;

        StatusChanged?.Invoke("Connected to Pusher");

        var sendTask = SendSubscribeMessages(cts.Token);
        var recvTask = ReceiveLoop(cts.Token);

        await Task.WhenAny(sendTask, recvTask);

        if (!_cts.IsCancellationRequested)
        {
            Disconnected?.Invoke();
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

        while (!ct.IsCancellationRequested && _ws?.State == WebSocketState.Open)
        {
            sb.Clear();
            WebSocketReceiveResult result;
            do
            {
                result = await _ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
                if (result.MessageType == WebSocketMessageType.Close)
                    return;
                sb.Append(Encoding.UTF8.GetString(buffer, 0, result.Count));
            } while (!result.EndOfMessage);

            HandleMessage(sb.ToString());
        }
    }

    private void HandleMessage(string raw)
    {
        try
        {
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            var evt = root.TryGetProperty("event", out var ev) ? ev.GetString() : null;

            if (evt == "pusher:connection_established")
            {
                StatusChanged?.Invoke("Connected to Pusher");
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

            content = EmotePattern.Replace(content, m => $":{m.Groups[2].Value}:");

            if (string.IsNullOrEmpty(content)) return;

            _msgTimes.Enqueue(DateTime.UtcNow);
            double mps = _msgTimes.Count / ChatRateWindow;

            if (!ShouldShow(user, content, isVerified, mps)) return;

            string color = ChatMessage.GetUserColor(user);
            var html = $"""
                <span style='color:#00D084;font-weight:bold'>[KICK]</span> <span style='color:{color}'><b>{user}</b></span>: {content}
                """;
            MessageReceived?.Invoke(html);
        }
        catch (JsonException) { }
        catch (Exception ex)
        {
            StatusChanged?.Invoke($"Msg error: {ex.Message}");
        }
    }

    private bool ShouldShow(string user, string msg, bool isVerified, double mps)
    {
        var f = _filters;
        var userLower = user.ToLowerInvariant();

        if (f.UserBlacklist.Any(u => string.Equals(u, userLower, StringComparison.OrdinalIgnoreCase)))
            return false;
        if (f.UserWhitelist.Any(u => string.Equals(u, userLower, StringComparison.OrdinalIgnoreCase)))
            return true;

        var msgLower = msg.ToLowerInvariant();
        foreach (var word in f.AlwaysBlockWords)
        {
            if (msgLower.Contains(word.ToLowerInvariant()))
                return false;
        }

        bool isFiltering = mps >= _threshold;

        if (isFiltering)
        {
            foreach (var word in f.VolumeBlockWords)
            {
                if (msgLower.Contains(word.ToLowerInvariant()))
                    return false;
            }

            var tokens = WordTokenPattern.Matches(msgLower).Select(m => m.Value).ToList();
            if (f.AllowQuestions && tokens.Count > 0 && (QuestionWords.Contains(tokens[0]) || msgLower.Contains('?')))
                return true;
            if (f.MinWords > 0 && tokens.Count >= f.MinWords)
                return true;
        }

        if (isVerified)
        {
            if (_bypassMember == "Always") return true;
            if (_bypassMember == "Never") return false;
        }

        if (isFiltering)
            return false;

        return true;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _cts.Cancel();
        try { _ws?.Dispose(); } catch { }
        _http.Dispose();
        _cts.Dispose();
    }
}
