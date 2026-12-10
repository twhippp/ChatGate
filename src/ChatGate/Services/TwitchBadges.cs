namespace ChatGate.Services;

// Twitch puts the badges a user earned in the IRC tag
//   badges=subscriber/1000,bits/1000,premium/1,moderator/1
// where the number is the badge version (sub tier 1000/2000/3000, bits tier, ...).
// The tag has no image, so the image URL comes from TwitchBadgeService. Until that
// map has the entry, the local role icon shows; the emoji is the last resort.
public static class TwitchBadges
{
    public static IEnumerable<(string Set, string Version)> ParseTag(string? badgesTag)
    {
        if (string.IsNullOrWhiteSpace(badgesTag)) yield break;

        foreach (string entry in badgesTag.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            string item = entry.Trim();
            if (item.Length == 0) continue;

            int slash = item.IndexOf('/');
            string set = slash > 0 ? item[..slash] : item;
            string version = slash > 0 ? item[(slash + 1)..] : "";
            if (set.Length == 0) continue;

            yield return (set, version);
        }
    }

    public static string Html(string set, string version, Func<string, string, string?>? urlFor)
    {
        string? url = urlFor?.Invoke(set, version);
        if (!string.IsNullOrEmpty(url))
            // 18px is Twitch chat's badge size; the page CSS centres the image.
            return $"<img src='{url}' alt='' height='18'> ";

        if (LocalToken(set) is { } token)
            return token;

        return EmojiFallback(set);
    }

    // The local PNGs the overlay already ships: mod, vip, sub.
    private static string? LocalToken(string set) => set.ToLowerInvariant() switch
    {
        "moderator" => "[M] ",
        "vip" => "[V] ",
        "subscriber" or "founder" or "sub-gifter" => "[S] ",
        "broadcaster" => "[B] ",
        _ => null
    };

    // Last resort, only for badges that have no image and no local PNG.
    private static string EmojiFallback(string set) => set.ToLowerInvariant() switch
    {
        "premium" or "prime" => "\U0001f451 ",
        "bits" or "bits-leader" => "\U0001f48e ",
        _ => ""
    };
}
