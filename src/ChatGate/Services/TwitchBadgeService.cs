using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;

namespace ChatGate.Services;

// Helix maps a badge set and version to the real CDN image:
//   GET https://api.twitch.tv/helix/chat/badges/global
//   GET https://api.twitch.tv/helix/chat/badges?broadcaster_id=<id>
// Both need the app's public client id plus a user token, which the redeems
// authorization already provides. The map is cached for 12 hours, so a stream
// works offline with yesterday's badges.
public sealed class TwitchBadgeService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
    private static readonly TimeSpan CacheLifetime = TimeSpan.FromHours(12);

    private readonly string _file;
    private readonly Dictionary<string, string> _urls = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private DateTime _fetchedUtc = DateTime.MinValue;

    public TwitchBadgeService(string? cacheFile = null)
    {
        _file = cacheFile ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "ChatGate", "twitch-badges.json");
        Load();
    }

    public int Count => _urls.Count;

    public string? GetUrl(string set, string version)
    {
        if (string.IsNullOrEmpty(set)) return null;
        return _urls.TryGetValue(Key(set, version), out string? url) ? url : null;
    }

    public async Task LoadAsync(
        string clientId,
        string accessToken,
        string? broadcasterId,
        CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(accessToken)) return;

        await _gate.WaitAsync(ct);
        try
        {
            if (_urls.Count > 0 && DateTime.UtcNow - _fetchedUtc < CacheLifetime) return;

            var map = await FetchAsync(
                "https://api.twitch.tv/helix/chat/badges/global", clientId, accessToken, ct);

            if (!string.IsNullOrEmpty(broadcasterId))
            {
                foreach (var pair in await FetchAsync(
                    $"https://api.twitch.tv/helix/chat/badges?broadcaster_id={Uri.EscapeDataString(broadcasterId)}",
                    clientId, accessToken, ct))
                {
                    map[pair.Key] = pair.Value;
                }
            }

            if (map.Count == 0) return;

            _urls.Clear();
            foreach (var pair in map) _urls[pair.Key] = pair.Value;
            _fetchedUtc = DateTime.UtcNow;
            Save();
        }
        catch
        {
            // Badges are an enhancement: keep whatever the cache already holds.
        }
        finally
        {
            _gate.Release();
        }
    }

    private static async Task<Dictionary<string, string>> FetchAsync(
        string url, string clientId, string accessToken, CancellationToken ct)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            request.Headers.TryAddWithoutValidation("Client-Id", clientId);

            using var response = await Http.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode) return result;

            return Parse(await response.Content.ReadAsStringAsync(ct));
        }
        catch
        {
            return result;
        }
    }

    // Shape: {"data":[{"set_id":"subscriber","versions":[{"id":"3000",
    // "image_url_1x":"...","image_url_2x":"..."}]}]}
    public static Dictionary<string, string> Parse(string json)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(json)) return map;

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("data", out var data) ||
                data.ValueKind != JsonValueKind.Array)
                return map;

            foreach (var set in data.EnumerateArray())
            {
                if (!set.TryGetProperty("set_id", out var setIdElement)) continue;
                string setId = setIdElement.GetString() ?? "";
                if (setId.Length == 0) continue;

                if (!set.TryGetProperty("versions", out var versions) ||
                    versions.ValueKind != JsonValueKind.Array)
                    continue;

                foreach (var version in versions.EnumerateArray())
                {
                    if (!version.TryGetProperty("id", out var idElement)) continue;
                    string id = idElement.GetString() ?? "";
                    if (id.Length == 0) continue;

                    string url = ReadUrl(version, "image_url_2x") ?? ReadUrl(version, "image_url_1x") ?? "";
                    if (url.Length == 0) continue;

                    map[Key(setId, id)] = url;
                }
            }
        }
        catch (JsonException)
        {
        }

        return map;
    }

    private static string? ReadUrl(JsonElement version, string name) =>
        version.TryGetProperty(name, out var element) &&
        element.GetString() is { Length: > 0 } value
            ? value
            : null;

    private static string Key(string set, string version) =>
        $"{set.Trim().ToLowerInvariant()}/{version.Trim()}";

    private sealed class CacheFile
    {
        public DateTime FetchedUtc { get; set; }
        public Dictionary<string, string> Urls { get; set; } = new();
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_file)) return;
            var cache = JsonSerializer.Deserialize<CacheFile>(File.ReadAllText(_file));
            if (cache == null) return;

            _fetchedUtc = cache.FetchedUtc;
            foreach (var pair in cache.Urls) _urls[pair.Key] = pair.Value;
        }
        catch
        {
            // A broken cache just means a fresh fetch.
        }
    }

    private void Save()
    {
        try
        {
            var cache = new CacheFile
            {
                FetchedUtc = _fetchedUtc,
                Urls = new Dictionary<string, string>(_urls, StringComparer.OrdinalIgnoreCase)
            };
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllText(_file, JsonSerializer.Serialize(cache,
                new JsonSerializerOptions { WriteIndented = false }));
        }
        catch
        {
        }
    }
}
