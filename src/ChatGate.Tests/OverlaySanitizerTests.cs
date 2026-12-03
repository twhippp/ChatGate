using ChatGate.Services;
using Xunit;

namespace ChatGate.Tests;

public class OverlaySanitizerTests
{
    [Fact]
    public void KeepsTheMessageIdASingleDeleteTargets()
    {
        string safe = OverlaySanitizer.Sanitize(
            "<span data-cg-msg='5f1d3c7a-9b2e-4f0a-8c46-112233445566' style='display:none'></span>");

        Assert.Contains("data-cg-msg=\"5f1d3c7a-9b2e-4f0a-8c46-112233445566\"", safe);
        Assert.Contains("style=\"display:none;\"", safe);
    }

    [Fact]
    public void KeepsTheMessageIdNextToAHostileMessage()
    {
        string safe = OverlaySanitizer.Sanitize(
            "<span data-cg-msg='abc123' style='display:none'></span>" +
            "<script>alert(1)</script><img src=x onerror=alert(1)>");

        Assert.StartsWith("<span", safe);
        Assert.Contains("data-cg-msg=\"abc123\"", safe);
        // Dropped markup survives only as escaped text, never as a live tag.
        Assert.DoesNotContain("<script", safe, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<img", safe, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("&lt;img", safe);
    }

    [Theory]
    [InlineData("abc\"><script>")]
    [InlineData("abc 123")]
    [InlineData("<b>")]
    [InlineData("")]
    public void DropsAnythingThatIsNotAMessageId(string value)
    {
        string safe = OverlaySanitizer.Sanitize($"<span data-cg-msg='{value}'></span>");

        Assert.DoesNotContain("data-cg-msg", safe);
        Assert.DoesNotContain("<script", safe, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void KeepsChatMarkupAndDropsEventHandlers()
    {
        string safe = OverlaySanitizer.Sanitize(
            "<span style='color:#ffffff' onclick='steal()'><b>user</b></span>: hello");

        Assert.Contains("<b>user</b>", safe);
        Assert.Contains("color:#ffffff", safe);
        Assert.DoesNotContain("onclick", safe);
    }
}
