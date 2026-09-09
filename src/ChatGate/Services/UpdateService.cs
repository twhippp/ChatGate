using System.Diagnostics;
using System.Net.Http;
using System.Text.Json;

namespace ChatGate.Services;

public class UpdateService
{
    private const string GitHubRepo = "twhippp/ChatGate";

    public static async Task<(string? Tag, string? Url)> CheckForUpdateAsync(string currentVersion)
    {
        try
        {
            using var http = new HttpClient();
            http.DefaultRequestHeaders.Add("User-Agent", "ChatGate-Updater");
            string json = await http.GetStringAsync($"https://api.github.com/repos/{GitHubRepo}/tags");

            var tags = JsonSerializer.Deserialize<List<GitHubTag>>(json);
            if (tags == null || tags.Count == 0) return (null, null);

            var current = Version.Parse(currentVersion.TrimStart('v'));
            string? latestTag = null;
            Version? latestVersion = null;

            foreach (var tag in tags)
            {
                if (Version.TryParse(tag.Name?.TrimStart('v'), out var v) && v > current)
                {
                    if (latestVersion == null || v > latestVersion)
                    {
                        latestVersion = v;
                        latestTag = tag.Name;
                    }
                }
            }

            if (latestTag == null) return (null, null);

            string url = $"https://github.com/{GitHubRepo}/releases/download/{latestTag}/ChatGate_Setup.exe";
            return (latestTag, url);
        }
        catch
        {
            return (null, null);
        }
    }

    public static async Task DownloadAndInstall(string url, string tag, Action<int>? progress = null)
    {
        string dest = Path.Combine(Path.GetTempPath(), $"ChatGate_Setup_{tag}.exe");
        using var http = new HttpClient();
        http.DefaultRequestHeaders.Add("User-Agent", "ChatGate-Updater");

        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
        var totalBytes = response.Content.Headers.ContentLength ?? -1L;

        await using var contentStream = await response.Content.ReadAsStreamAsync();
        await using var fileStream = File.Create(dest);

        byte[] buffer = new byte[8192];
        long totalRead = 0;
        int bytesRead;

        while ((bytesRead = await contentStream.ReadAsync(buffer)) > 0)
        {
            await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead));
            totalRead += bytesRead;
            if (totalBytes > 0)
                progress?.Invoke((int)(totalRead * 100 / totalBytes));
        }

        Process.Start(new ProcessStartInfo(dest) { UseShellExecute = true });
        Environment.Exit(0);
    }

    private class GitHubTag
    {
        public string? Name { get; set; }
    }
}
