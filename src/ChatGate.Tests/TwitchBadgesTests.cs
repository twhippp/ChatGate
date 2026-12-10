using ChatGate.Services;
using Xunit;

namespace ChatGate.Tests;

public class TwitchBadgesTests
{
    [Fact]
    public void BadgeTagSplitsIntoSetAndVersion()
    {
        var badges = TwitchBadges.ParseTag("subscriber/3000,bits/1000,premium/1,moderator/1").ToList();

        Assert.Equal(4, badges.Count);
        Assert.Equal(("subscriber", "3000"), badges[0]);
        Assert.Equal(("bits", "1000"), badges[1]);
        Assert.Equal(("premium", "1"), badges[2]);
        Assert.Equal(("moderator", "1"), badges[3]);
    }

    [Fact]
    public void ImageWinsWhenTheUrlIsKnown()
    {
        string html = TwitchBadges.Html(
            "subscriber", "3000",
            (set, version) => set == "subscriber" && version == "3000"
                ? "https://static-cdn.jtvnw.net/badges/v1/abc/3000/2"
                : null);

        Assert.StartsWith("<img src='https://static-cdn.jtvnw.net/badges/v1/abc/3000/2'", html);
        Assert.DoesNotContain("💎", html);
    }

    [Fact]
    public void LocalRoleIconIsSecond()
    {
        Assert.Equal("[M] ", TwitchBadges.Html("moderator", "1", null));
        Assert.Equal("[V] ", TwitchBadges.Html("vip", "1", null));
        Assert.Equal("[S] ", TwitchBadges.Html("subscriber", "2000", null));
    }

    [Fact]
    public void EmojiIsTheLastResort()
    {
        Assert.Contains("💎", TwitchBadges.Html("bits", "1000", null));
        Assert.Contains("👑", TwitchBadges.Html("premium", "1", null));
        Assert.Equal("", TwitchBadges.Html("something-new", "1", null));
    }

    [Fact]
    public void BadgeImageUrlSurvivesTheSanitizer()
    {
        string line = TwitchBadges.Html("subscriber", "3000",
            (_, _) => "https://static-cdn.jtvnw.net/badges/v1/abc/3000/2");

        string clean = OverlaySanitizer.Sanitize(line + "<span><b>alice</b></span>: hi");

        Assert.Contains("https://static-cdn.jtvnw.net/badges/v1/abc/3000/2", clean);
    }

    [Fact]
    public void ForeignImageHostIsStillStripped()
    {
        string clean = OverlaySanitizer.Sanitize("<img src='https://evil.example/badge.png'>");

        // The tag is dropped (or shown as plain text); no image is loaded.
        Assert.DoesNotContain("<img", clean);
    }
}
