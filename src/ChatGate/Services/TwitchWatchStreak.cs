using System.Web;

namespace ChatGate.Services;

// A viewer can share a watch streak, and Twitch then posts it in chat for every
// viewer. The message is a USERNOTICE, not a PRIVMSG:
//
//   @badges=;display-name=someone;login=someone;msg-id=viewermilestone;
//   msg-param-category=watch-streak;msg-param-copoReward=450;
//   msg-param-id=...;msg-param-value=10;...
//   :tmi.twitch.tv USERNOTICE #channel :the viewer's own message
//
// msg-param-value is the number of consecutive streams watched. The old parser
// looked for msg-id=watch-streak, which Twitch does not send, so the shared
// streak never reached the overlay. The local counter in WatchStreakService is
// only the fallback for viewers who do not share.
public static class TwitchWatchStreak
{
    public static bool TryParse(
        IReadOnlyDictionary<string, string> tags,
        string? content,
        out string user,
        out int streak,
        out string message)
    {
        user = "";
        streak = 0;
        message = (content ?? "").Trim();

        string msgId = tags.TryGetValue("msg-id", out var id) ? id : "";

        bool isMilestone =
            msgId.Equals("viewermilestone", StringComparison.OrdinalIgnoreCase) &&
            tags.TryGetValue("msg-param-category", out var category) &&
            category.Equals("watch-streak", StringComparison.OrdinalIgnoreCase);

        // Kept for a direct notice, in case Twitch ever sends one.
        bool isDirect = msgId.Equals("watch-streak", StringComparison.OrdinalIgnoreCase);
        if (!isMilestone && !isDirect) return false;

        string valueKey = isMilestone ? "msg-param-value" : "msg-param-streak-months";
        if (!tags.TryGetValue(valueKey, out var raw) || !int.TryParse(raw, out streak) || streak <= 0)
            return false;

        if (tags.TryGetValue("display-name", out var name) && !string.IsNullOrWhiteSpace(name))
            user = name;
        else if (tags.TryGetValue("login", out var login) && !string.IsNullOrWhiteSpace(login))
            user = login;
        else
            user = "A viewer";

        return true;
    }

    // Same banner shape as the other Twitch events. "shared" separates this
    // broadcast streak from the local fallback marker next to a name.
    public static string Format(string user, int streak, string? message = "")
    {
        string html =
            "<span style='background-color:#ff8c0022; border-left:3px solid #ff8c00; padding:2px 6px;'>" +
            $"\U0001f525 <b style='color:#ff8c00'>{HttpUtility.HtmlEncode(user)}</b> shared a " +
            $"<b style='color:#ff8c00'>{streak} stream</b> streak!";

        if (!string.IsNullOrWhiteSpace(message))
            html += $" <span style='color:#efeff1'>{HttpUtility.HtmlEncode(message.Trim())}</span>";

        return html + "</span>";
    }
}
