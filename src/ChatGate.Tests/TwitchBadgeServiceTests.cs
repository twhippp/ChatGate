using ChatGate.Services;
using Xunit;

namespace ChatGate.Tests;

public class TwitchBadgeServiceTests
{
    // The shape of GET /helix/chat/badges/global.
    private const string Json = """
        {
          "data": [
            {
              "set_id": "subscriber",
              "versions": [
                { "id": "0", "image_url_1x": "https://static-cdn.jtvnw.net/badges/v1/a/0/1",
                  "image_url_2x": "https://static-cdn.jtvnw.net/badges/v1/a/0/2" },
                { "id": "3000", "image_url_1x": "https://static-cdn.jtvnw.net/badges/v1/a/3000/1",
                  "image_url_2x": "https://static-cdn.jtvnw.net/badges/v1/a/3000/2" }
              ]
            },
            {
              "set_id": "bits",
              "versions": [
                { "id": "1000", "image_url_1x": "https://static-cdn.jtvnw.net/badges/v1/b/1000/1" }
              ]
            },
            {
              "set_id": "premium",
              "versions": [
                { "id": "1", "image_url_1x": "https://static-cdn.jtvnw.net/badges/v1/c/1/1",
                  "image_url_2x": "https://static-cdn.jtvnw.net/badges/v1/c/1/2" }
              ]
            }
          ]
        }
        """;

    [Fact]
    public void SetsAndVersionsBecomeUrls()
    {
        var map = TwitchBadgeService.Parse(Json);

        Assert.Equal(4, map.Count);
        Assert.Equal("https://static-cdn.jtvnw.net/badges/v1/a/3000/2", map["subscriber/3000"]);
        Assert.Equal("https://static-cdn.jtvnw.net/badges/v1/b/1000/1", map["bits/1000"]);
        Assert.Equal("https://static-cdn.jtvnw.net/badges/v1/c/1/2", map["premium/1"]);
    }

    [Fact]
    public void LookupIgnoresCaseAndNeedsAnExactVersion()
    {
        var map = TwitchBadgeService.Parse(Json);

        Assert.True(map.ContainsKey("Premium/1"));
        Assert.False(map.ContainsKey("premium/2"));
    }

    [Fact]
    public void BrokenOrEmptyJsonIsIgnored()
    {
        Assert.Empty(TwitchBadgeService.Parse(""));
        Assert.Empty(TwitchBadgeService.Parse("{not json"));
        Assert.Empty(TwitchBadgeService.Parse("""{"data":[]}"""));
    }
}
