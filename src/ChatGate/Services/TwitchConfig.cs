namespace ChatGate.Services;

internal static class TwitchConfig
{
    // Public client ID from the Twitch Developer Console. A client secret is never used.
    public const string ClientId = "689ruz4klzyxh1yv7dll827nayzk94";
    public const string RedemptionScopes = "channel:read:redemptions";
    // Custom Power-ups are intentionally out of scope: they need bits:read and a separate EventSub type.
}
