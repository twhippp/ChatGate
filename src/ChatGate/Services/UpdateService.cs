using System.Diagnostics;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ChatGate.Services;

public class UpdateService
{
    private const string GitHubRepo = "twhippp/ChatGate";
    private const string InstallerName = "ChatGate_Setup.exe";

    public static async Task<(string? Tag, string? Url)> CheckForUpdateAsync(string currentVersion)
    {
        try
        {
            using var http = new HttpClient();
            http.DefaultRequestHeaders.Add("User-Agent", "ChatGate-Updater");
            string json = await http.GetStringAsync($"https://api.github.com/repos/{GitHubRepo}/releases");
            return PickUpdate(json, currentVersion);
        }
        catch
        {
            return (null, null);
        }
    }

    // GitHub sends draft and assets in lower case, so the options must ignore case.
    private static readonly JsonSerializerOptions ReleaseJson = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public static (string? Tag, string? Url) PickUpdate(string json, string currentVersion)
    {
        var releases = JsonSerializer.Deserialize<List<GitHubRelease>>(json, ReleaseJson);
        if (releases == null) return (null, null);

        string? latestTag = null;
        string? latestUrl = null;
        foreach (var release in releases)
        {
            // A draft is not released: its tag exists, but its download answers 404.
            if (release.Draft || string.IsNullOrEmpty(release.TagName)) continue;
            if (!IsNewer(release.TagName, currentVersion)) continue;
            if (latestTag != null && !IsNewer(release.TagName, latestTag)) continue;

            latestTag = release.TagName;
            latestUrl = release.Assets?
                .FirstOrDefault(asset => asset.Name == InstallerName)?.Url;
        }

        if (latestTag == null) return (null, null);

        return (latestTag, latestUrl ??
            $"https://github.com/{GitHubRepo}/releases/download/{latestTag}/{InstallerName}");
    }

    // Prereleases are releases too: 1.1.0-beta is newer than 0.9.0, while an installed
    // 1.0.0 must ignore an older 0.4.1-beta.
    public static bool IsNewer(string latestTag, string currentTag)
    {
        if (!TryParseTag(latestTag, out Version latest, out string latestPre)) return false;
        if (!TryParseTag(currentTag, out Version current, out string currentPre)) return true;

        if (latest != current) return latest > current;

        // The same number: a release is newer than its own prerelease.
        if (string.IsNullOrEmpty(latestPre)) return !string.IsNullOrEmpty(currentPre);
        if (string.IsNullOrEmpty(currentPre)) return false;
        return string.CompareOrdinal(latestPre, currentPre) > 0;
    }

    public static bool TryParseTag(string tag, out Version version, out string prerelease)
    {
        version = new Version(0, 0);
        prerelease = "";

        string text = tag.Trim().TrimStart('v', 'V');
        int dash = text.IndexOf('-');
        if (dash >= 0)
        {
            prerelease = text[(dash + 1)..];
            text = text[..dash];
        }

        if (!Version.TryParse(text, out Version? parsed) || parsed is null) return false;
        version = parsed;
        return true;
    }

    public static bool VerifySha256(byte[] data, string expected)
    {
        string want = expected.Trim();
        if (want.Length == 0) return false;

        string actual = Convert.ToHexString(SHA256.HashData(data));
        return string.Equals(actual, want, StringComparison.OrdinalIgnoreCase);
    }

    // A release checksum asset is either bare hex or "<hex>  <filename>".
    public static string ShaHexFromLine(string line)
    {
        string text = line.Trim();
        int space = text.IndexOfAny([' ', '\t']);
        return space > 0 ? text[..space] : text;
    }

    public static async Task DownloadAndInstall(string url, string tag, Action<int>? progress = null)
    {
        using var http = new HttpClient();
        http.DefaultRequestHeaders.Add("User-Agent", "ChatGate-Updater");

        byte[] data;
        using (var response = await http.GetAsync(url))
        {
            response.EnsureSuccessStatusCode();
            data = await response.Content.ReadAsByteArrayAsync();
        }
        progress?.Invoke(90);

        string expected;
        using (var checksum = await http.GetAsync(url + ".sha256"))
        {
            checksum.EnsureSuccessStatusCode();
            expected = ShaHexFromLine(await checksum.Content.ReadAsStringAsync());
        }

        if (!VerifySha256(data, expected))
            throw new InvalidDataException($"The {tag} installer did not match its published SHA-256.");

        string dest = Path.Combine(Path.GetTempPath(), $"ChatGate_Setup_{tag}.exe");
        await File.WriteAllBytesAsync(dest, data);
        progress?.Invoke(100);

        Process.Start(new ProcessStartInfo(dest) { UseShellExecute = true });
        Environment.Exit(0);
    }

    private class GitHubRelease
    {
        [JsonPropertyName("tag_name")]
        public string? TagName { get; set; }

        public bool Draft { get; set; }

        public List<GitHubAsset>? Assets { get; set; }
    }

    private class GitHubAsset
    {
        public string? Name { get; set; }

        [JsonPropertyName("browser_download_url")]
        public string? Url { get; set; }
    }
}
