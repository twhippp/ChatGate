using ChatGate.Services;
using Xunit;

namespace ChatGate.Tests;

public class WatchStreakServiceTests
{
    private readonly string _path =
        Path.Combine(Path.GetTempPath(), $"chatgate-streaks-{Guid.NewGuid():N}.json");

    private DateTime _now = new(2026, 12, 1, 20, 0, 0, DateTimeKind.Utc);

    private WatchStreakService NewService() => new(_path, () => _now);

    private void NextStreamGap() => _now = _now.AddHours(20);

    [Fact]
    public void StreakCountsConsecutiveStreams()
    {
        var service = NewService();

        service.BeginStream("Tyler");
        Assert.Equal(1, service.RecordAttendance("Tyler", "alice"));
        service.EndStream("Tyler");

        NextStreamGap();
        service.BeginStream("tyler");
        Assert.Equal(2, service.RecordAttendance("TYLER", "Alice"));
        service.EndStream("tyler");

        NextStreamGap();
        service.BeginStream("tyler");
        Assert.Equal(3, service.RecordAttendance("tyler", "alice"));

        File.Delete(_path);
    }

    [Fact]
    public void MissingAStreamResetsTheCount()
    {
        var service = NewService();

        service.BeginStream("tyler");
        service.RecordAttendance("tyler", "alice");
        service.EndStream("tyler");

        NextStreamGap();
        service.BeginStream("tyler");
        service.RecordAttendance("tyler", "bob");
        service.EndStream("tyler");

        NextStreamGap();
        service.BeginStream("tyler");
        Assert.Equal(1, service.RecordAttendance("tyler", "alice"));

        File.Delete(_path);
    }

    [Fact]
    public void ReconnectInsideTheGapIsTheSameStream()
    {
        var service = NewService();

        service.BeginStream("tyler");
        service.RecordAttendance("tyler", "alice");

        // A dropped connection five minutes later must not count twice.
        _now = _now.AddMinutes(5);
        service.BeginStream("tyler");
        Assert.Equal(1, service.RecordAttendance("tyler", "alice"));

        File.Delete(_path);
    }

    [Fact]
    public void StreakSurvivesARestart()
    {
        NewService().RecordAttendance("tyler", "alice");

        NextStreamGap();
        var restarted = NewService();
        restarted.BeginStream("tyler");

        Assert.Equal(2, restarted.RecordAttendance("tyler", "alice"));

        File.Delete(_path);
    }

    [Fact]
    public void SharedStreakOverridesTheLocalCount()
    {
        var service = NewService();
        service.BeginStream("tyler");
        Assert.Equal(1, service.RecordAttendance("tyler", "alice"));

        // Twitch broadcast a shared streak of 12; that value wins.
        service.SyncSharedStreak("tyler", "alice", 12);
        Assert.Equal(12, service.CurrentStreak("tyler", "alice"));

        // A repeat message from the same stream does not count again.
        Assert.Equal(12, service.RecordAttendance("tyler", "alice"));

        // The next stream continues from the shared number.
        NextStreamGap();
        service.BeginStream("tyler");
        Assert.Equal(13, service.RecordAttendance("tyler", "alice"));

        File.Delete(_path);
    }

    [Fact]
    public void MarkerShowsOnlyFromTwoStreams()
    {
        string line = "<span style='color:#fff'><b>alice</b></span>: hello";

        Assert.Equal(line, WatchStreakService.DecorateChatLine(line, 1));

        string decorated = WatchStreakService.DecorateChatLine(line, 4);
        Assert.Contains("4 streams", decorated);
        Assert.Contains("<b>alice</b>", decorated);
    }

    [Fact]
    public void MarkerSurvivesTheOverlaySanitizer()
    {
        string line = "<span style='color:#fff'><b>alice</b></span>: hello";

        string clean = OverlaySanitizer.Sanitize(WatchStreakService.DecorateChatLine(line, 4));

        Assert.Contains("4 streams", clean);
        Assert.Contains("#ff8c00", clean);
        Assert.Contains("hello", clean);
    }

    [Fact]
    public void OnlyChatLinesYieldAUser()
    {
        Assert.True(WatchStreakService.TryGetChatUser(
            "<span style='color:#fff'><b>alice</b></span>: hi", out string user));
        Assert.Equal("alice", user);

        // Event banners are not chat and must not count as attendance.
        Assert.False(WatchStreakService.TryGetChatUser(
            "<span>\U0001f525 <b style='color:#ff8c00'>alice</b> has a streak</span>", out _));
    }
}
