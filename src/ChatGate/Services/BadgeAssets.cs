namespace ChatGate.Services;

// The badge PNGs ship as "[m].png", "[v].png", "[s].png", "[k].png" and
// "[t].png". The loader used to look for "mod.png"/"vip.png"/..., found
// nothing, and every badge fell back to its emoji stand-in. The plain names
// stay in the list for older installs.
public static class BadgeAssets
{
    public static IReadOnlyList<string> FileNames(char token) => char.ToLowerInvariant(token) switch
    {
        'm' => ["[m].png", "mod.png"],
        'v' => ["[v].png", "vip.png"],
        's' => ["[s].png", "sub.png"],
        'k' => ["[k].png", "kick.png"],
        't' => ["[t].png", "twitch.png"],
        _ => []
    };

    public static string? FindFile(string directory, char token)
    {
        foreach (string name in FileNames(token))
        {
            string path = Path.Combine(directory, name);
            if (File.Exists(path)) return path;
        }
        return null;
    }
}
