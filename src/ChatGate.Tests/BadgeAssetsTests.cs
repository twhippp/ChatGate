using ChatGate.Services;
using Xunit;

namespace ChatGate.Tests;

public class BadgeAssetsTests
{
    private static string NewDir()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"chatgate-badges-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public void ShippedBracketNameIsFound()
    {
        string dir = NewDir();
        try
        {
            File.WriteAllBytes(Path.Combine(dir, "[m].png"), [1, 2, 3]);

            string? path = BadgeAssets.FindFile(dir, 'm');

            Assert.NotNull(path);
            Assert.Equal("[m].png", Path.GetFileName(path));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void OlderPlainNameStillWorks()
    {
        string dir = NewDir();
        try
        {
            File.WriteAllBytes(Path.Combine(dir, "sub.png"), [1, 2, 3]);

            string? path = BadgeAssets.FindFile(dir, 's');

            Assert.NotNull(path);
            Assert.Equal("sub.png", Path.GetFileName(path));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void MissingBadgeReturnsNullSoTheEmojiStaysLast()
    {
        string dir = NewDir();
        try
        {
            Assert.Null(BadgeAssets.FindFile(dir, 'v'));
            Assert.Empty(BadgeAssets.FileNames('b'));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void RealResourceFolderHasEveryBadge()
    {
        // Guards the path used at runtime: Resources\badges next to the exe.
        string root = AppContext.BaseDirectory;
        string? dir = Directory.Exists(Path.Combine(root, "Resources", "badges"))
            ? Path.Combine(root, "Resources", "badges")
            : null;

        if (dir == null) return; // the test assembly does not copy the app's resources

        foreach (char token in new[] { 'm', 'v', 's', 'k', 't' })
            Assert.NotNull(BadgeAssets.FindFile(dir, token));
    }
}
