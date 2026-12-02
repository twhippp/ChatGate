using System.Net;
using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace ChatGate.Services;

internal sealed class TwitchEventSubService : IDisposable
{
    private const string DefaultUrl = "wss://eventsub.wss.twitch.tv/ws";
    private const string SubscriptionUrl = "https://api.twitch.tv/helix/eventsub/subscriptions";
    private const string CustomRewardType = "channel.channel_points_custom_reward_redemption.add";
    private const string AutomaticRewardType = "channel.channel_points_automatic_reward_redemption.add";
    private static readonly TimeSpan KeepaliveTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan WelcomeTimeout = TimeSpan.FromSeconds(15);

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    private readonly string _clientId;
    private readonly string _broadcasterId;
    private readonly Func<CancellationToken, Task<string?>> _tokenProvider;
    private readonly CancellationTokenSource _cts = new();
    private readonly HashSet<string> _seenRedemptions = new(StringComparer.Ordinal);
    private readonly object _seenLock = new();

    private ClientWebSocket? _socket;
    private Task? _runTask;
    private volatile bool _needsReauth;

    public event Action<string, string, string>? RedeemReceived;
    public event Action<string>? StatusChanged;

    public TwitchEventSubService(
        string clientId,
        string broadcasterId,
        Func<CancellationToken, Task<string?>> tokenProvider)
    {
        _clientId = clientId;
        _broadcasterId = broadcasterId;
        _tokenProvider = tokenProvider;
    }

    public void Start()
    {
        if (_runTask != null) return;
        _runTask = Task.Run(() => RunAsync(_cts.Token));
    }

    public async Task StopAsync()
    {
        _cts.Cancel();
        var socket = _socket;
        if (socket != null) await CloseSocketAsync(socket);

        if (_runTask != null)
        {
            try { await _runTask; } catch { }
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        try { _socket?.Abort(); } catch { }
        try { _socket?.Dispose(); } catch { }
    }

    private async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && !_needsReauth)
        {
            try
            {
                await ReceiveConnectionAsync(DefaultUrl, false, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (SubscriptionException ex)
            {
                // The subscription handler already published CUSTOM REWARD SUBSCRIPTION FAILED.
                TwitchLog.Write($"EventSub subscription error: {ex.Message}");
            }
            catch (Exception ex)
            {
                TwitchLog.Write($"EventSub connection error: {ex.Message}");
                StatusChanged?.Invoke("RECONNECTING");
            }

            if (ct.IsCancellationRequested || _needsReauth) break;
            try { await Task.Delay(TimeSpan.FromSeconds(5), ct); } catch { break; }
        }

        StatusChanged?.Invoke(_needsReauth ? "REAUTHORIZE" : "STOPPED");
    }

    private async Task ReceiveConnectionAsync(string url, bool inheritedSubscriptions, CancellationToken ct)
    {
        var socket = new ClientWebSocket();
        _socket = socket;
        StatusChanged?.Invoke("CONNECTING");

        try
        {
            await socket.ConnectAsync(new Uri(url), ct);
            await ReceiveLoopAsync(socket, inheritedSubscriptions, ct);
        }
        catch
        {
            try { socket.Abort(); } catch { }
            socket.Dispose();
            if (ReferenceEquals(_socket, socket)) _socket = null;
            throw;
        }
    }

    private async Task ReceiveLoopAsync(
        ClientWebSocket initialSocket,
        bool inheritedSubscriptions,
        CancellationToken ct)
    {
        var socket = initialSocket;
        try
        {
            while (socket.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                string? json = await ReceiveMessageAsync(socket, ct);
                if (json == null) return;

                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                string messageType = root.GetProperty("metadata").GetProperty("message_type").GetString() ?? "";
                var payload = root.GetProperty("payload");

                switch (messageType)
                {
                    case "session_welcome":
                        if (inheritedSubscriptions)
                        {
                            // A migrated session already owns the old subscriptions. Do not POST them again.
                            inheritedSubscriptions = false;
                            StatusChanged?.Invoke("CONNECTED");
                            break;
                        }

                        if (!await SubscribeAsync(payload, ct)) return;
                        break;

                    case "session_keepalive":
                        break;

                    case "session_reconnect":
                    {
                        var session = payload.GetProperty("session");
                        string? reconnectUrl = session.TryGetProperty("reconnect_url", out var reconnect)
                            ? reconnect.GetString()
                            : null;
                        if (string.IsNullOrEmpty(reconnectUrl)) break;

                        StatusChanged?.Invoke("RECONNECTING");
                        ClientWebSocket? replacement;
                        try
                        {
                            // Keep the old socket open until the replacement has sent its welcome.
                            replacement = await MigrateAsync(reconnectUrl, ct);
                        }
                        catch (OperationCanceledException) when (ct.IsCancellationRequested)
                        {
                            throw;
                        }
                        catch (Exception ex)
                        {
                            TwitchLog.Write($"EventSub migration error: {ex.Message}");
                            if (_needsReauth) return;
                            StatusChanged?.Invoke("RECONNECTING");
                            continue;
                        }

                        if (_needsReauth)
                        {
                            replacement.Dispose();
                            return;
                        }

                        await CloseSocketAsync(socket);
                        socket.Dispose();
                        socket = replacement;
                        _socket = socket;
                        inheritedSubscriptions = true;
                        StatusChanged?.Invoke("CONNECTED");
                        break;
                    }

                    case "revocation":
                        _needsReauth = true;
                        return;

                    case "notification":
                        HandleNotification(payload);
                        break;
                }
            }
        }
        finally
        {
            try { socket.Dispose(); } catch { }
            if (ReferenceEquals(_socket, socket)) _socket = null;
        }
    }

    private async Task<ClientWebSocket> MigrateAsync(string url, CancellationToken ct)
    {
        var socket = new ClientWebSocket();
        try
        {
            StatusChanged?.Invoke("CONNECTING");
            await socket.ConnectAsync(new Uri(url), ct);

            using var welcomeTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            welcomeTimeout.CancelAfter(WelcomeTimeout);

            while (true)
            {
                string? json = await ReceiveMessageAsync(socket, welcomeTimeout.Token);
                if (json == null)
                    throw new WebSocketException("EventSub reconnect closed before welcome.");

                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                string type = root.GetProperty("metadata").GetProperty("message_type").GetString() ?? "";
                var payload = root.GetProperty("payload");

                if (type == "session_welcome")
                {
                    TwitchLog.Write("EventSub migrated to replacement session");
                    return socket;
                }

                if (type == "revocation")
                {
                    _needsReauth = true;
                    throw new InvalidOperationException("EventSub replacement session was revoked.");
                }

                if (type == "notification") HandleNotification(payload);
                // Keepalives and nested reconnect requests are ignored until welcome.
            }
        }
        catch
        {
            try { socket.Abort(); } catch { }
            socket.Dispose();
            throw;
        }
    }

    private async Task<bool> SubscribeAsync(JsonElement payload, CancellationToken ct)
    {
        string sessionId = payload.GetProperty("session").GetProperty("id").GetString() ?? "";
        string? accessToken = await _tokenProvider(ct);
        if (string.IsNullOrEmpty(accessToken))
        {
            _needsReauth = true;
            return false;
        }

        StatusChanged?.Invoke("AUTHORIZING");
        bool custom = await TrySubscribeAsync(CustomRewardType, "1", sessionId, accessToken, ct);
        if (_needsReauth) return false;
        if (!custom)
        {
            StatusChanged?.Invoke("CUSTOM REWARD SUBSCRIPTION FAILED");
            throw new SubscriptionException("Could not subscribe to custom channel-point redeems.");
        }

        bool automatic = await TrySubscribeAsync(AutomaticRewardType, "1", sessionId, accessToken, ct);
        if (_needsReauth) return false;

        StatusChanged?.Invoke(automatic
            ? "CONNECTED"
            : "CONNECTED (AUTOMATIC REWARDS UNAVAILABLE)");
        return true;
    }

    private async Task<bool> TrySubscribeAsync(
        string type,
        string version,
        string sessionId,
        string accessToken,
        CancellationToken ct)
    {
        try
        {
            var body = new
            {
                type,
                version,
                condition = new { broadcaster_user_id = _broadcasterId },
                transport = new { method = "websocket", session_id = sessionId }
            };

            using var request = new HttpRequestMessage(HttpMethod.Post, SubscriptionUrl);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            request.Headers.TryAddWithoutValidation("Client-Id", _clientId);
            request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

            using var response = await Http.SendAsync(request, ct);
            string responseBody = await response.Content.ReadAsStringAsync(ct);

            if (response.StatusCode == HttpStatusCode.Unauthorized)
                _needsReauth = true;

            if (response.StatusCode == HttpStatusCode.Conflict)
            {
                TwitchLog.Write($"EventSub subscription {type} v{version} already exists for this session");
                return true;
            }

            if (!response.IsSuccessStatusCode)
            {
                TwitchLog.Write($"EventSub subscribe {type} v{version} failed ({(int)response.StatusCode}): {responseBody}");
                return false;
            }

            TwitchLog.Write($"EventSub subscribed {type} v{version}");
            return true;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            TwitchLog.Write($"EventSub subscribe {type} v{version} error: {ex.Message}");
            return false;
        }
    }

    private async Task<string?> ReceiveMessageAsync(ClientWebSocket socket, CancellationToken ct)
    {
        var buffer = new byte[64 * 1024];
        using var message = new MemoryStream();
        WebSocketReceiveResult result;

        do
        {
            using var receiveTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            receiveTimeout.CancelAfter(KeepaliveTimeout);
            try
            {
                result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), receiveTimeout.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new TimeoutException("EventSub keepalive timed out.");
            }

            if (result.MessageType == WebSocketMessageType.Close) return null;
            message.Write(buffer, 0, result.Count);
        } while (!result.EndOfMessage);

        return message.Length == 0 ? string.Empty : Encoding.UTF8.GetString(message.ToArray());
    }

    private void HandleNotification(JsonElement payload)
    {
        string subscriptionType = payload.GetProperty("subscription").GetProperty("type").GetString() ?? "";
        if (subscriptionType != CustomRewardType && subscriptionType != AutomaticRewardType) return;

        var redemption = payload.GetProperty("event");
        string id = redemption.TryGetProperty("id", out var idElement) ? idElement.GetString() ?? "" : "";
        if (!string.IsNullOrEmpty(id))
        {
            lock (_seenLock)
            {
                if (!_seenRedemptions.Add(id)) return;
                if (_seenRedemptions.Count > 2000) _seenRedemptions.Clear();
            }
        }

        string user = redemption.TryGetProperty("user_name", out var userName)
            ? userName.GetString() ?? ""
            : "";
        string reward = "";
        string cost = "";

        if (redemption.TryGetProperty("reward", out var rewardElement) &&
            rewardElement.ValueKind == JsonValueKind.Object)
        {
            if (rewardElement.TryGetProperty("title", out var title))
                reward = title.GetString() ?? "";
            if (rewardElement.TryGetProperty("cost", out var costElement))
                cost = costElement.ValueKind == JsonValueKind.Number
                    ? costElement.GetInt32().ToString()
                    : costElement.ToString();
        }

        if (string.IsNullOrEmpty(reward))
            reward = subscriptionType == AutomaticRewardType ? "Automatic reward" : "Reward";
        if (cost == "0") cost = "";

        RedeemReceived?.Invoke(user, reward, cost);
    }

    private static async Task CloseSocketAsync(ClientWebSocket socket)
    {
        try
        {
            if (socket.State == WebSocketState.Open)
            {
                using var closeTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "closing", closeTimeout.Token);
            }
        }
        catch
        {
            try { socket.Abort(); } catch { }
        }
    }

    private sealed class SubscriptionException : Exception
    {
        public SubscriptionException(string message) : base(message) { }
    }
}
