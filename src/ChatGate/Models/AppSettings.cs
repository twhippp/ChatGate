using System.Text.Json.Serialization;

namespace ChatGate.Models;

public class AppSettings
{
    // Platform channels
    public string TwitchChannel { get; set; } = "piratesoftware";
    public string YtHandle { get; set; } = "";
    public string KickChannel { get; set; } = "";
    public string TiktokHandle { get; set; } = "";

    // Display
    public double Mps { get; set; } = 3.0;
    public int Opacity { get; set; } = 100;
    public int PosX { get; set; } = 100;
    public int PosY { get; set; } = 100;
    public int Width { get; set; } = 400;
    public int Height { get; set; } = 600;
    public bool DarkMode { get; set; } = true;
    public int FontSize { get; set; } = 22;
    public bool MinimizeToTray { get; set; } = true;
    public bool CombinedMps { get; set; } = true;
    public bool Metrics { get; set; } = true;
    public bool LaunchWithObs { get; set; } = false;
    public bool ShowLinkPreviews { get; set; } = true;

    // Bypass
    public string BypassBroadcaster { get; set; } = "Normal";
    public string BypassMod { get; set; } = "Normal";
    public string BypassVip { get; set; } = "Normal";
    public string BypassSub { get; set; } = "Normal";
    public string BypassYtMember { get; set; } = "Normal";
    public string BypassYtSubscriber { get; set; } = "Normal";
    public string BypassKickVerified { get; set; } = "Normal";
    public string BypassTiktokFollower { get; set; } = "Normal";

    // Filters
    public List<string> AlwaysBlockWords { get; set; } = [];
    public List<string> VolumeBlockWords { get; set; } = [];
    public List<string> UserWhitelist { get; set; } = [];
    public List<string> UserBlacklist { get; set; } = [];
    public int MinWords { get; set; } = 0;
    public bool AllowQuestions { get; set; } = true;

    // Events
    public bool ShowRaids { get; set; } = true;
    public bool ShowSubs { get; set; } = true;
    public bool ShowBits { get; set; } = true;
    public bool ShowAnnouncements { get; set; } = true;
    public bool ShowFirstChat { get; set; } = false;
    public bool ShowWatchStreaks { get; set; } = true;

    // TTS
    public bool TtsReadMessages { get; set; } = false;
    public int TtsMinWords { get; set; } = 1;
    public List<string> TtsUserNicknames { get; set; } = [];
    public List<string> TtsUserBlacklist { get; set; } = [];

    public FilterSettings ToFilterSettings() => new()
    {
        AlwaysBlockWords = AlwaysBlockWords,
        VolumeBlockWords = VolumeBlockWords,
        UserWhitelist = UserWhitelist,
        UserBlacklist = UserBlacklist,
        MinWords = MinWords,
        AllowQuestions = AllowQuestions
    };
}

public class FilterSettings
{
    public List<string> AlwaysBlockWords { get; set; } = [];
    public List<string> VolumeBlockWords { get; set; } = [];
    public List<string> UserWhitelist { get; set; } = [];
    public List<string> UserBlacklist { get; set; } = [];
    public int MinWords { get; set; } = 0;
    public bool AllowQuestions { get; set; } = true;
}

public class EventFlags
{
    public bool ShowRaids { get; set; } = true;
    public bool ShowSubs { get; set; } = true;
    public bool ShowBits { get; set; } = true;
    public bool ShowAnnouncements { get; set; } = true;
    public bool ShowFirstChat { get; set; } = false;
    public bool ShowWatchStreaks { get; set; } = true;
}
