using ChatGate.Models;
using ChatGate.Services;
using Xunit;

namespace ChatGate.Tests;

public class MessageFilterTests
{
    private static FilterSettings Settings(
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

    [Fact]
    public void BlacklistedUserIsHidden()
    {
        var f = Settings(blacklist: ["Troll"]);
        Assert.Equal(MessageFilter.Decision.Hide,
            MessageFilter.CheckUserAndWords("troll", "why is the stream late", f, isFiltering: true));
    }

    [Fact]
    public void WhitelistedUserIsShownEvenWithAlwaysBlockedWord()
    {
        var f = Settings(always: ["crypto"], whitelist: ["Mod"]);
        Assert.Equal(MessageFilter.Decision.Show,
            MessageFilter.CheckUserAndWords("mod", "crypto giveaway", f, isFiltering: true));
    }

    [Fact]
    public void AlwaysBlockedWordIsHiddenAtAnySpeed()
    {
        var f = Settings(always: ["crypto"]);
        Assert.Equal(MessageFilter.Decision.Hide,
            MessageFilter.CheckUserAndWords("someone", "free CRYPTO here", f, isFiltering: false));
    }

    [Fact]
    public void VolumeBlockedWordOnlyHidesWhileFiltering()
    {
        var f = Settings(volume: ["gg"]);
        Assert.Equal(MessageFilter.Decision.Hide,
            MessageFilter.CheckUserAndWords("someone", "gg", f, isFiltering: true));
        Assert.Equal(MessageFilter.Decision.None,
            MessageFilter.CheckUserAndWords("someone", "gg", f, isFiltering: false));
    }

    [Fact]
    public void NoRuleMatchLeavesTheDecisionToThePlatform()
    {
        var f = Settings(always: ["crypto"], volume: ["gg"]);
        Assert.Equal(MessageFilter.Decision.None,
            MessageFilter.CheckUserAndWords("someone", "how does the overlay work", f, isFiltering: true));
    }

    [Fact]
    public void QuestionPassesTheVolumeGate()
    {
        var f = Settings(minWords: 8);
        Assert.True(MessageFilter.AllowsQuestionOrLength("what time is it", f));
    }

    [Fact]
    public void QuestionWordsAreCaseInsensitive()
    {
        var f = Settings(minWords: 8);
        Assert.True(MessageFilter.AllowsQuestionOrLength("WHY is that", f));
    }

    [Fact]
    public void ShortReplyFailsTheVolumeGate()
    {
        var f = Settings(minWords: 5);
        Assert.False(MessageFilter.AllowsQuestionOrLength("lol", f));
    }

    [Fact]
    public void MessageLongEnoughPassesTheVolumeGate()
    {
        var f = Settings(minWords: 5);
        Assert.True(MessageFilter.AllowsQuestionOrLength("that was a great play", f));
    }

    [Fact]
    public void QuestionsCanBeTurnedOff()
    {
        var f = Settings(minWords: 0, allowQuestions: false);
        Assert.False(MessageFilter.AllowsQuestionOrLength("why is that?", f));
    }

    [Fact]
    public void UserColourIsStableAcrossRuns()
    {
        // FNV-1a over ASCII: the same hue the Python sidecars compute.
        Assert.Equal("hsl(239, 80%, 75%)", ChatMessage.GetUserColor("alice"));
        Assert.Equal("hsl(284, 80%, 75%)", ChatMessage.GetUserColor("bob"));
        Assert.Equal(ChatMessage.GetUserColor("alice"), ChatMessage.GetUserColor("alice"));
    }
}
