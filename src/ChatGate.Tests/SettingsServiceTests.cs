using ChatGate.Services;
using Xunit;

namespace ChatGate.Tests;

public class SettingsServiceTests
{
    // The shape 0.4.1-beta writes: snake_case, with entries that contain spaces.
    private const string LegacyJson = """
        {
          "twitch_channel": "someone",
          "yt_handle": "@someone",
          "kick_channel": "someone",
          "mps": 7.5,
          "opacity": 65,
          "pos_x": -20,
          "pos_y": 300,
          "width": 520,
          "height": 700,
          "dark_mode": false,
          "font_size": 28,
          "bypass_broadcaster": "Always",
          "bypass_yt_member": "Never",
          "always_block_words": ["let's go", "good morning"],
          "user_blacklist": ["Troll"],
          "min_words": 4,
          "show_raids": false,
          "tts_read_messages": true,
          "tts_user_nicknames": ["Mod:the mod"],
          "tts_user_blacklist": ["Quiet"]
        }
        """;

    [Fact]
    public void LegacySettingsSurviveMigration()
    {
        var s = SettingsService.ParseLegacy(LegacyJson);

        Assert.NotNull(s);
        Assert.Equal("someone", s!.TwitchChannel);
        Assert.Equal("@someone", s.YtHandle);
        Assert.Equal("someone", s.KickChannel);
        Assert.Equal(7.5, s.Mps);
        Assert.Equal(65, s.Opacity);
        Assert.Equal(-20, s.PosX);
        Assert.Equal(300, s.PosY);
        Assert.Equal(520, s.Width);
        Assert.Equal(700, s.Height);
        Assert.False(s.DarkMode);
        Assert.Equal(28, s.FontSize);
        Assert.Equal("Always", s.BypassBroadcaster);
        Assert.Equal("Never", s.BypassYtMember);
        Assert.Equal(["let's go", "good morning"], s.AlwaysBlockWords);
        Assert.Equal(["Troll"], s.UserBlacklist);
        Assert.Equal(4, s.MinWords);
        Assert.False(s.ShowRaids);
        Assert.True(s.TtsReadMessages);
        Assert.Equal(["Mod:the mod"], s.TtsUserNicknames);
        Assert.Equal(["Quiet"], s.TtsUserBlacklist);
    }

    [Fact]
    public void OwnFormatRoundTrips()
    {
        var s = new ChatGate.Models.AppSettings
        {
            TwitchChannel = "someone",
            Mps = 2.5,
            Opacity = 40,
            AlwaysBlockWords = ["let's go"],
            TtsUserNicknames = ["Mod:the mod"],
        };

        var parsed = SettingsService.Parse(SettingsService.ToJson(s));

        Assert.NotNull(parsed);
        Assert.Equal("someone", parsed!.TwitchChannel);
        Assert.Equal(2.5, parsed.Mps);
        Assert.Equal(40, parsed.Opacity);
        Assert.Equal(["let's go"], parsed.AlwaysBlockWords);
        Assert.Equal(["Mod:the mod"], parsed.TtsUserNicknames);
    }

    [Fact]
    public void UnknownKeysDoNotDiscardKnownOnes()
    {
        var parsed = SettingsService.ParseLegacy("""{ "twitch_channel": "someone", "legacy_only": 3 }""");

        Assert.NotNull(parsed);
        Assert.Equal("someone", parsed!.TwitchChannel);
    }

    [Fact]
    public void BrokenJsonIsNotAConfig()
    {
        Assert.Null(SettingsService.Parse("{ not json"));
        Assert.Null(SettingsService.ParseLegacy("{ not json"));
    }
}
