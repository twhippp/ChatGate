using System.Net.Http.Headers;
using System.Text.Json;

namespace ChatGate.Services;

internal sealed class TwitchDeviceCode
{
    public string DeviceCode { get; init; } = "";
    public string UserCode { get; init; } = "";
    public string VerificationUri { get; init; } = "";
    public int ExpiresIn { get; init; }
    public int Interval { get; init; }
}

internal sealed class TwitchToken
{
    public string AccessToken { get; set; } = "";
    public string RefreshToken { get; set; } = "";
    public DateTimeOffset ExpiresAt { get; set; }

    public bool IsExpiring => ExpiresAt <= DateTimeOffset.UtcNow.AddMinutes(5);
}

internal sealed class TwitchUser
{
    public string Id { get; init; } = "";
    public string Login { get; init; } = "";
    public string DisplayName { get; init; } = "";
}

internal sealed class TwitchAuthException : Exception
{
    public TwitchAuthException(string message) : base(message) { }
}

internal sealed class TwitchAuthService
{
    private const string DeviceUrl = "https://id.twitch.tv/oauth2/device";
    private const string TokenUrl = "https://id.twitch.tv/oauth2/token";
    private const string UsersUrl = "https://api.twitch.tv/helix/users";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private static readonly string TokenFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ChatGate", "twitch-token.bin");
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };
    private static readonly SemaphoreSlim TokenLock = new(1, 1);

    private readonly string _clientId;

    public TwitchAuthService(string clientId)
    {
        _clientId = clientId;
    }

    public async Task<TwitchDeviceCode> StartDeviceCodeAsync(CancellationToken ct = default)
    {
        var form = new Dictionary<string, string>
        {
            ["client_id"] = _clientId,
            ["scopes"] = TwitchConfig.RedemptionScopes
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, DeviceUrl)
        {
            Content = new FormUrlEncodedContent(form)
        };
        using var response = await Http.SendAsync(request, ct);
        string body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
            throw new TwitchAuthException($"Twitch device authorization failed ({(int)response.StatusCode}): {body}");

        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        return new TwitchDeviceCode
        {
            DeviceCode = root.GetProperty("device_code").GetString() ?? "",
            UserCode = root.GetProperty("user_code").GetString() ?? "",
            VerificationUri = root.GetProperty("verification_uri").GetString() ?? "https://www.twitch.tv/activate",
            ExpiresIn = root.TryGetProperty("expires_in", out var expires) && expires.TryGetInt32(out int expiresIn) ? expiresIn : 1800,
            Interval = root.TryGetProperty("interval", out var interval) && interval.TryGetInt32(out int seconds) ? seconds : 5
        };
    }

    public async Task<TwitchToken> PollForTokenAsync(TwitchDeviceCode device, CancellationToken ct = default)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(Math.Max(30, device.ExpiresIn));
        int interval = Math.Max(1, device.Interval);

        while (DateTimeOffset.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();

            var form = new Dictionary<string, string>
            {
                ["client_id"] = _clientId,
                ["scopes"] = TwitchConfig.RedemptionScopes,
                ["device_code"] = device.DeviceCode,
                ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code"
            };

            using var request = new HttpRequestMessage(HttpMethod.Post, TokenUrl)
            {
                Content = new FormUrlEncodedContent(form)
            };
            using var response = await Http.SendAsync(request, ct);
            string body = await response.Content.ReadAsStringAsync(ct);

            if (response.IsSuccessStatusCode)
            {
                var token = ParseToken(body);
                await SaveTokenAsync(token, ct);
                return token;
            }

            string error = ReadError(body);
            if (error.Contains("authorization_pending", StringComparison.OrdinalIgnoreCase))
            {
                await Task.Delay(TimeSpan.FromSeconds(interval), ct);
                continue;
            }
            if (error.Contains("slow_down", StringComparison.OrdinalIgnoreCase))
            {
                interval += 5;
                await Task.Delay(TimeSpan.FromSeconds(interval), ct);
                continue;
            }
            if (error.Contains("expired_token", StringComparison.OrdinalIgnoreCase))
                throw new TwitchAuthException("The Twitch authorization code expired. Please try again.");
            if (error.Contains("access_denied", StringComparison.OrdinalIgnoreCase))
                throw new TwitchAuthException("Twitch authorization was denied.");

            throw new TwitchAuthException($"Twitch authorization failed: {error}");
        }

        throw new TwitchAuthException("Twitch authorization timed out. Please try again.");
    }

    public async Task<TwitchToken?> EnsureValidTokenAsync(CancellationToken ct = default)
    {
        await TokenLock.WaitAsync(ct);
        TwitchToken? token = null;
        try
        {
            token = await LoadTokenUnlockedAsync(ct);
            if (token == null) return null;
            if (!token.IsExpiring) return token;
            if (string.IsNullOrEmpty(token.RefreshToken)) return null;

            var form = new Dictionary<string, string>
            {
                ["client_id"] = _clientId,
                ["grant_type"] = "refresh_token",
                ["refresh_token"] = token.RefreshToken
            };

            using var response = await Http.PostAsync(TokenUrl, new FormUrlEncodedContent(form), ct);
            string body = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode)
            {
                // Only 400/401 prove the refresh token is invalid. A network/server error must not delete it.
                int status = (int)response.StatusCode;
                return status is 400 or 401 ? null : token;
            }

            var refreshed = ParseToken(body);
            if (string.IsNullOrEmpty(refreshed.RefreshToken)) refreshed.RefreshToken = token.RefreshToken;
            await SaveTokenUnlockedAsync(refreshed, ct);
            return refreshed;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // Keep the existing token through transient network/refresh failures.
            return token;
        }
        finally
        {
            TokenLock.Release();
        }
    }

    public async Task<TwitchUser> GetCurrentUserAsync(TwitchToken token, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, UsersUrl);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken);
        request.Headers.TryAddWithoutValidation("Client-Id", _clientId);

        using var response = await Http.SendAsync(request, ct);
        string body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
            throw new TwitchAuthException($"Twitch user lookup failed ({(int)response.StatusCode}): {body}");

        using var doc = JsonDocument.Parse(body);
        var data = doc.RootElement.GetProperty("data");
        if (data.GetArrayLength() == 0)
            throw new TwitchAuthException("Twitch returned no user for this token.");

        var user = data[0];
        return new TwitchUser
        {
            Id = user.GetProperty("id").GetString() ?? "",
            Login = user.GetProperty("login").GetString() ?? "",
            DisplayName = user.TryGetProperty("display_name", out var displayName)
                ? displayName.GetString() ?? ""
                : ""
        };
    }

    public async Task<TwitchToken?> LoadTokenAsync(CancellationToken ct = default)
    {
        await TokenLock.WaitAsync(ct);
        try
        {
            return await LoadTokenUnlockedAsync(ct);
        }
        finally
        {
            TokenLock.Release();
        }
    }

    public void ClearToken()
    {
        TokenLock.Wait();
        try
        {
            if (File.Exists(TokenFile)) File.Delete(TokenFile);
        }
        catch
        {
            // A stale token can still be replaced by the next authorization.
        }
        finally
        {
            TokenLock.Release();
        }
    }

    private static async Task<TwitchToken?> LoadTokenUnlockedAsync(CancellationToken ct)
    {
        try
        {
            if (!File.Exists(TokenFile)) return null;
            byte[] encrypted = await File.ReadAllBytesAsync(TokenFile, ct);
            byte[] plain = Dpapi.Unprotect(encrypted);
            return JsonSerializer.Deserialize<TwitchToken>(plain, JsonOptions);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private static async Task SaveTokenAsync(TwitchToken token, CancellationToken ct)
    {
        await TokenLock.WaitAsync(ct);
        try
        {
            await SaveTokenUnlockedAsync(token, ct);
        }
        finally
        {
            TokenLock.Release();
        }
    }

    private static async Task SaveTokenUnlockedAsync(TwitchToken token, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(TokenFile)!);
        byte[] plain = JsonSerializer.SerializeToUtf8Bytes(token, JsonOptions);
        byte[] encrypted = Dpapi.Protect(plain);
        string temp = TokenFile + ".tmp";
        await File.WriteAllBytesAsync(temp, encrypted, ct);
        File.Move(temp, TokenFile, true);
    }

    private static TwitchToken ParseToken(string body)
    {
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;

        string accessToken = root.GetProperty("access_token").GetString() ?? "";
        string refreshToken = root.TryGetProperty("refresh_token", out var refresh)
            ? refresh.GetString() ?? ""
            : "";
        int expiresIn = root.TryGetProperty("expires_in", out var expires) && expires.TryGetInt32(out int seconds)
            ? seconds
            : 3600;

        return new TwitchToken
        {
            AccessToken = accessToken,
            RefreshToken = refreshToken,
            ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(expiresIn)
        };
    }

    private static string ReadError(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("message", out var message))
                return message.GetString() ?? body;
            if (doc.RootElement.TryGetProperty("error", out var error))
                return error.GetString() ?? body;
        }
        catch
        {
            // Fall through to the raw body.
        }
        return body;
    }
}
