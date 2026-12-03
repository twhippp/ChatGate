using System.Text;
using ChatGate.Services;
using Xunit;

namespace ChatGate.Tests;

public class UpdateServiceTests
{
    [Theory]
    [InlineData("v1.1.0-beta", "0.9.0", true)]
    [InlineData("v0.4.1-beta", "1.0.0", false)]
    [InlineData("v1.0.0", "1.0.0", false)]
    [InlineData("v1.0.0-beta", "1.0.0", false)]
    [InlineData("v1.0.1", "1.0.0", true)]
    [InlineData("1.2.0", "1.10.0", false)]
    public void IsNewerComparesTags(string latest, string current, bool expected)
    {
        Assert.Equal(expected, UpdateService.IsNewer(latest, current));
    }

    [Fact]
    public void PrereleaseTagParses()
    {
        Assert.True(UpdateService.TryParseTag("v1.1.0-beta.2", out Version version, out string prerelease));
        Assert.Equal(new Version(1, 1, 0), version);
        Assert.Equal("beta.2", prerelease);
    }

    [Fact]
    public void JunkTagIsRejected()
    {
        Assert.False(UpdateService.TryParseTag("nightly", out _, out _));
    }

    [Fact]
    public void ChecksumMatchesItsBytes()
    {
        byte[] data = Encoding.UTF8.GetBytes("installer payload");
        string digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data));

        Assert.True(UpdateService.VerifySha256(data, digest));
        Assert.True(UpdateService.VerifySha256(data, digest.ToLowerInvariant()));
    }

    [Fact]
    public void TamperedDownloadIsRejected()
    {
        byte[] data = Encoding.UTF8.GetBytes("installer payload");
        string digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data));
        byte[] tampered = Encoding.UTF8.GetBytes("installer payloaD");

        Assert.False(UpdateService.VerifySha256(tampered, digest));
        Assert.False(UpdateService.VerifySha256(data, ""));
        Assert.False(UpdateService.VerifySha256(data, "not-a-digest"));
    }

    [Fact]
    public void ChecksumAssetLineIsParsed()
    {
        const string digest = "9F86D081884C7D659A2FEAA0C55AD015A3BF4F1B2B0B822CD15D6C15B0F00A08";
        Assert.Equal(digest, UpdateService.ShaHexFromLine($"{digest}  ChatGate_Setup.exe"));
        Assert.Equal(digest, UpdateService.ShaHexFromLine(digest));
        Assert.Equal(digest, UpdateService.ShaHexFromLine($"  {digest}\r\n"));
    }

    [Fact]
    public void APublishedReleaseIsOffered()
    {
        const string json = """
            [
              {"tag_name":"0.9.0","draft":false,"assets":[
                {"name":"ChatGate_Setup.exe","browser_download_url":"https://example.test/0.9.0/ChatGate_Setup.exe"}]}
            ]
            """;

        var (tag, url) = UpdateService.PickUpdate(json, "0.8.0");

        Assert.Equal("0.9.0", tag);
        Assert.Equal("https://example.test/0.9.0/ChatGate_Setup.exe", url);
    }

    [Fact]
    public void ADraftIsNotAnUpdate()
    {
        const string json = """[{"tag_name":"1.1.0","draft":true,"assets":[]}]""";

        var (tag, url) = UpdateService.PickUpdate(json, "1.0.0");

        Assert.Null(tag);
        Assert.Null(url);
    }

    [Fact]
    public void ANeededDraftLosesToAnOlderPublishedRelease()
    {
        const string json = """
            [
              {"tag_name":"1.1.0","draft":true,"assets":[]},
              {"tag_name":"1.0.0","draft":false,"assets":[]},
              {"tag_name":"0.9.0","draft":false,"assets":[]}
            ]
            """;

        Assert.Equal("1.0.0", UpdateService.PickUpdate(json, "0.8.0").Tag);
    }

    [Fact]
    public void AReleaseWithoutTheInstallerAssetUsesItsUrl()
    {
        const string json = """[{"tag_name":"1.1.0","draft":false,"assets":[]}]""";

        var (tag, url) = UpdateService.PickUpdate(json, "1.0.0");

        Assert.Equal("1.1.0", tag);
        Assert.Equal(
            "https://github.com/twhippp/ChatGate/releases/download/1.1.0/ChatGate_Setup.exe", url);
    }
}
