using ChatGate.Services;
using Xunit;

namespace ChatGate.Tests;

public class OverlayHistoryTests
{
    private static List<string> Lines(int count) =>
        Enumerable.Range(1, count).Select(i => $"line {i}").ToList();

    [Fact]
    public void ShortLogIsNotTrimmed()
    {
        var lines = Lines(OverlayHistory.MaxLines);

        Assert.Equal(0, OverlayHistory.Trim(lines));
        Assert.Equal(OverlayHistory.MaxLines, lines.Count);
        Assert.Equal("line 1", lines[0]);
    }

    [Fact]
    public void OneLineOverTheCapKeepsTheNewest()
    {
        var lines = Lines(OverlayHistory.MaxLines + 1);

        int drop = OverlayHistory.Trim(lines);

        Assert.Equal(OverlayHistory.MaxLines + 1 - OverlayHistory.KeepLines, drop);
        Assert.Equal(OverlayHistory.KeepLines, lines.Count);
        // The newest line survives; the oldest ones go.
        Assert.Equal($"line {OverlayHistory.MaxLines + 1}", lines[^1]);
        Assert.Equal($"line {drop + 1}", lines[0]);
        Assert.DoesNotContain("line 1", lines);
    }

    [Fact]
    public void TrimNeverEmptiesTheLog()
    {
        var lines = Lines(OverlayHistory.MaxLines + 200);

        OverlayHistory.Trim(lines);

        Assert.NotEmpty(lines);
        Assert.Equal(OverlayHistory.KeepLines, lines.Count);
        Assert.Equal($"line {OverlayHistory.MaxLines + 200}", lines[^1]);
    }
}
