using ChatGate.Services;
using Xunit;

namespace ChatGate.Tests;

public class TwitchWatchStreakTests
{
    // Real shape of the shared-streak notice (Twitch developer forum sample).
    private const string SharedTags =
        "badge-info=;badges=;color=;display-name=someone;emotes=;flags=;id=6f40990e;login=someone;" +
        "mod=0;msg-id=viewermilestone;msg-param-category=watch-streak;msg-param-copoReward=450;" +
        "msg-param-id=STREAKID;msg-param-value=10;room-id=75066807;subscriber=1;" +
        "system-msg=someone\\swatched\\s10\\sconsecutive\\sstreams\\sand\\ssparked\\sa\\swatch\\sstreak!;" +
        "tmi-sent-ts=1709092012899;user-id=1;user-type=;vip=0";

    private static Dictionary<string, string> Tags(string raw) =>
        raw.Split(';')
           .Select(part => part.Split('=', 2))
           .ToDictionary(p => p[0], p => p.Length > 1 ? p[1] : "");

    [Fact]
    public void SharedStreakNoticeIsParsed()
    {
        bool ok = TwitchWatchStreak.TryParse(
            Tags(SharedTags), "gg", out string user, out int streak, out string message);

        Assert.True(ok);
        Assert.Equal("someone", user);
        Assert.Equal(10, streak);
        Assert.Equal("gg", message);
    }

    [Fact]
    public void OtherViewerMilestonesAreIgnored()
    {
        var tags = Tags(SharedTags.Replace("watch-streak", "modiversary"));

        Assert.False(TwitchWatchStreak.TryParse(tags, "", out _, out _, out _));
    }

    [Fact]
    public void MissingCountIsIgnored()
    {
        var tags = Tags(SharedTags.Replace("msg-param-value=10", "msg-param-value=0"));

        Assert.False(TwitchWatchStreak.TryParse(tags, "", out _, out _, out _));
    }

    [Fact]
    public void PlainChatIsNotAStreak()
    {
        var tags = new Dictionary<string, string> { ["msg-id"] = "" , ["display-name"] = "someone" };

        Assert.False(TwitchWatchStreak.TryParse(tags, "hello", out _, out _, out _));
    }

    [Fact]
    public void BannerShowsTheSharedStreakAndTheViewerMessage()
    {
        string html = TwitchWatchStreak.Format("alice", 7, "back again <b>");

        Assert.Contains("alice", html);
        Assert.Contains("7", html);
        Assert.Contains("shared", html);
        Assert.Contains("back again &lt;b&gt;", html);
        Assert.DoesNotContain("<b>", html);
    }
}
