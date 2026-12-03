using System.Text.Json;
using ChatGate.Services;
using Xunit;

namespace ChatGate.Tests;

public class KickServiceTests
{
    [Fact]
    public void EmotesBecomeImagesTheOverlayKeeps()
    {
        string html = KickService.FormatEmotes("hi [emote:12345:kappa] there");

        Assert.Contains("<img src='https://files.kick.com/emotes/12345/fullsize'", html);
        Assert.DoesNotContain("[emote:", html);

        string safe = OverlaySanitizer.Sanitize(html);
        Assert.Contains("<img src=\"https://files.kick.com/emotes/12345/fullsize\"", safe);
        Assert.Contains("alt=\"kappa\"", safe);
        Assert.Contains("width=\"24\"", safe);
    }

    [Theory]
    [InlineData("""{"identity":{"badges":[{"type":"subscriber","text":"6 months"}]}}""", true)]
    [InlineData("""{"identity":{"badges":[{"type":"moderator"}]}}""", false)]
    [InlineData("""{"identity":{}}""", false)]
    [InlineData("""{"username":"viewer"}""", false)]
    [InlineData("""[]""", false)]
    public void ReadsTheSubscriberBadge(string sender, bool expected)
    {
        using var doc = JsonDocument.Parse(sender);

        Assert.Equal(expected, KickService.IsSubscriber(doc.RootElement));
    }
}
