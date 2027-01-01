using ChatGate.Models;
using ChatGate.Services;
using Xunit;

namespace ChatGate.Tests;

// The gate must change what gets shown, not only what the header says. Below the
// limit every normal message passes. At or above it, short low-value chat is hidden
// while questions and longer messages pass. Combined MPS reads one shared window.
public class GateTests
{
    private const double Limit = 3.0;
    private const double Open = 1.0;
    private const double Closed = 6.0;

    private static readonly List<string> NoRoles = [];

    private static FilterSettings Filters(
        string[]? always = null,
        string[]? volume = null,
        string[]? whitelist = null,
        string[]? blacklist = null,
        int minWords = 0,
        bool allowQuestions = true) => new()
    {
        AlwaysBlockWords = always is null ? [] : [.. always],
        VolumeBlockWords = volume is null ? [] : [.. volume],
        UserWhitelist = whitelist is null ? [] : [.. whitelist],
        UserBlacklist = blacklist is null ? [] : [.. blacklist],
        MinWords = minWords,
        AllowQuestions = allowQuestions,
    };

    private static Dictionary<string, string> TwitchBypass(string modRule) => new()
    {
        ["broadcaster"] = "Normal",
        ["mod"] = modRule,
        ["vip"] = "Normal",
        ["sub"] = "Normal",
    };

    private static TwitchService Twitch(FilterSettings filters, RateMeter? shared = null, bool combined = false)
        => new("channel", Limit, TwitchBypass("Normal"), filters, new EventFlags(), shared ?? new RateMeter(), combined);

    private static TwitchService TwitchMod(FilterSettings filters, string modRule)
        => new("channel", Limit, TwitchBypass(modRule), filters, new EventFlags(), new RateMeter(), combined: false);

    private static YouTubeService YouTube(FilterSettings filters, string memberRule = "Normal", RateMeter? shared = null, bool combined = false)
        => new("handle", Limit, memberRule, filters, shared ?? new RateMeter(), combined);

    private static KickService Kick(FilterSettings filters, string memberRule = "Normal", RateMeter? shared = null, bool combined = false)
        => new("channel", Limit, memberRule, filters, shared ?? new RateMeter(), combined);

    // Twitch

    [Fact]
    public void TwitchShowsShortChatWhileTheGateIsOpen()
    {
        using var twitch = Twitch(Filters());
        Assert.True(twitch.ShouldShow("viewer", "lol", NoRoles, Open));
    }

    [Fact]
    public void TwitchHidesShortLowValueChatWhileTheGateIsClosed()
    {
        using var twitch = Twitch(Filters());
        Assert.False(twitch.ShouldShow("viewer", "lol", NoRoles, Closed));
    }

    [Fact]
    public void TwitchKeepsQuestionsAndLongMessagesWhileTheGateIsClosed()
    {
        using var twitch = Twitch(Filters());
        Assert.True(twitch.ShouldShow("viewer", "why is that", NoRoles, Closed));
        Assert.True(twitch.ShouldShow("viewer", "that was a really great play today", NoRoles, Closed));
    }

    [Fact]
    public void TwitchHidesAlwaysBlockedWordsEvenWhenTheGateIsOpen()
    {
        using var twitch = Twitch(Filters(always: ["crypto"]));
        Assert.False(twitch.ShouldShow("viewer", "free crypto here", NoRoles, Open));
    }

    [Fact]
    public void TwitchHidesVolumeBlockedWordsOnlyWhileTheGateIsClosed()
    {
        using var twitch = Twitch(Filters(volume: ["gg"]));
        Assert.True(twitch.ShouldShow("viewer", "gg", NoRoles, Open));
        Assert.False(twitch.ShouldShow("viewer", "gg", NoRoles, Closed));
    }

    [Fact]
    public void TwitchBypassRulesWinOverTheGate()
    {
        using var always = TwitchMod(Filters(), "Always");
        using var never = TwitchMod(Filters(), "Never");

        Assert.True(always.ShouldShow("mod", "lol", ["mod"], Closed));
        Assert.False(never.ShouldShow("mod", "why is that", ["mod"], Closed));
    }

    [Fact]
    public void TwitchCombinedModeFiltersOnTheSharedSpeed()
    {
        var shared = new RateMeter();
        var now = DateTime.UtcNow;
        for (int i = 0; i < 20; i++) shared.Record(now); // 4.0 MPS across the pool

        using var combined = Twitch(Filters(), shared, combined: true);
        using var separate = Twitch(Filters(), new RateMeter(), combined: false);

        Assert.Equal(4.0, combined.CurrentMps(now), 3);
        Assert.Equal(0.0, separate.CurrentMps(now), 3);
    }

    // YouTube

    [Fact]
    public void YouTubeGateShowsOrHidesBySpeed()
    {
        using var yt = YouTube(Filters());

        Assert.True(yt.ShouldShow("viewer", "lol", isMember: false, Open));
        Assert.False(yt.ShouldShow("viewer", "lol", isMember: false, Closed));
        Assert.True(yt.ShouldShow("viewer", "why is that", isMember: false, Closed));
    }

    [Fact]
    public void YouTubeMemberBypassWinsOverTheGate()
    {
        using var always = YouTube(Filters(), memberRule: "Always");
        using var never = YouTube(Filters(), memberRule: "Never");

        Assert.True(always.ShouldShow("member", "lol", isMember: true, Closed));
        Assert.False(never.ShouldShow("member", "why is that", isMember: true, Closed));
    }

    [Fact]
    public void YouTubeCombinedModeFiltersOnTheSharedSpeed()
    {
        var shared = new RateMeter();
        var now = DateTime.UtcNow;
        for (int i = 0; i < 20; i++) shared.Record(now);

        using var combined = YouTube(Filters(), shared: shared, combined: true);
        using var separate = YouTube(Filters(), shared: new RateMeter(), combined: false);

        Assert.Equal(4.0, combined.CurrentMps(now), 3);
        Assert.Equal(0.0, separate.CurrentMps(now), 3);
    }

    // Kick

    [Fact]
    public void KickGateShowsOrHidesBySpeed()
    {
        using var kick = Kick(Filters());

        Assert.True(kick.ShouldShow("viewer", "lol", isVerified: false, Open));
        Assert.False(kick.ShouldShow("viewer", "lol", isVerified: false, Closed));
        Assert.True(kick.ShouldShow("viewer", "why is that", isVerified: false, Closed));
    }

    [Fact]
    public void KickMemberBypassWinsOverTheGate()
    {
        using var always = Kick(Filters(), memberRule: "Always");
        using var never = Kick(Filters(), memberRule: "Never");

        Assert.True(always.ShouldShow("member", "lol", isVerified: true, Closed));
        Assert.False(never.ShouldShow("member", "why is that", isVerified: true, Closed));
    }

    [Fact]
    public void KickCombinedModeFiltersOnTheSharedSpeed()
    {
        var shared = new RateMeter();
        var now = DateTime.UtcNow;
        for (int i = 0; i < 20; i++) shared.Record(now);

        using var combined = Kick(Filters(), shared: shared, combined: true);
        using var separate = Kick(Filters(), shared: new RateMeter(), combined: false);

        Assert.Equal(4.0, combined.CurrentMps(now), 3);
        Assert.Equal(0.0, separate.CurrentMps(now), 3);
    }

    // The shared window

    [Fact]
    public void RateMeterCountsOnlyTheLastFiveSeconds()
    {
        var meter = new RateMeter();
        var t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        for (int i = 0; i < 15; i++) meter.Record(t0);

        Assert.Equal(3.0, meter.Mps(t0.AddSeconds(1)), 3);
        Assert.Equal(0.0, meter.Mps(t0.AddSeconds(6)), 3);
    }

    [Fact]
    public void RateMeterResets()
    {
        var meter = new RateMeter();
        var t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        for (int i = 0; i < 10; i++) meter.Record(t0);

        meter.Reset();

        Assert.Equal(0.0, meter.Mps(t0), 3);
    }
}
