using System.Collections.Concurrent;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Web;
using ChatGate.Models;

namespace ChatGate.Services;

public sealed partial class TwitchService : IChatSource, IDisposable
{
    public string Platform => "twitch";

    private static readonly HttpClient SharedHttp = new();
#if DEBUG
    private static readonly bool DiagnosticLogging = true; // Temporary: Debug-build announcement/CAP diagnosis.
#else
    private static readonly bool DiagnosticLogging = false;
#endif

    private static void Log(string msg)
    {
        if (!DiagnosticLogging) return;
        TwitchLog.Write("Twitch", msg);
    }

    private static bool IsCapLine(string rest)
    {
        string command = rest;
        if (command.StartsWith(':'))
        {
            int space = command.IndexOf(' ');
            if (space < 0) return false;
            command = command.Substring(space + 1);
        }
        return command.StartsWith("CAP ", StringComparison.Ordinal);
    }

    private readonly string _channel;
    private double _threshold;
    private readonly RateMeter _sharedRate;
    private bool _combined;

    public bool SuppressRedeemHeuristics { get; set; }

    // Maps a badge set and version (sub tier, bits, prime, roles) to the real
    // Twitch CDN image. Set by MainWindow from TwitchBadgeService; when it returns
    // null the local role icon shows, then the emoji.
    public Func<string, string, string?>? BadgeUrl { get; set; }
    private Dictionary<string, string> _bypass;
    private FilterSettings _filters;
    private EventFlags _eventFlags;

    private readonly object _lock = new();
    private readonly ConcurrentQueue<DateTime> _msgTimes = new();
    private TcpClient? _tcp;
    private SslStream? _stream;
    private volatile bool _joined;
    private CancellationTokenSource _cts = new();
    private Thread? _ircThread;
    private Thread? _statsThread;

    public bool IsRunning { get; private set; }

    public event Action<string>? MessageReceived;
    public event Action<double, bool>? StatsUpdated;
    public event Action<string>? StatusChanged;
    public event Action? Disconnected;
    public event Action<string, string, string>? RedeemReceived;
    public event Action<string>? ModDelete;
    public event Action<string>? MessageDeleted;
    public event Action<int, int>? EmoteProgress;

    private static readonly Dictionary<string, string> TwitchNativeGlobalEmotes = new()
    {
        ["Kappa"] = "25",
        ["PogChamp"] = "305954156",
        ["4Head"] = "354",
        ["KappaPride"] = "55338",
        ["BibleThump"] = "86",
        ["ResidentSleeper"] = "245",
        ["cmonBruh"] = "100833",
        ["MingLee"] = "68855",
        ["FeelsDankMan"] = "1902",
        ["FeelsBadMan"] = "1901",
        ["FeelsGoodMan"] = "1900",
        ["KappaWealth"] = "121789",
        ["KappaClaus"] = "1491726",
        ["KappaRoss"] = "1443380",
        ["TheThing"] = "1115725",
        ["PeoplesChamp"] = "29617",
        ["SwiftRage"] = "28",
        ["LUL"] = "425618",
        ["LULW"] = "1130346",
        ["PogU"] = "1315202",
        ["WideHard"] = "466917",
        ["NotLikeThis"] = "112443",
        ["HeyGuys"] = "81469",
        ["SingsMic"] = "1062987",
        ["catJAM"] = "834303",
        ["D:"] = "68",
        [":)"] = "1",
        [":("] = "2",
        [":D"] = "3",
        ["B)"] = "4",
        [";)"] = "5",
        ["Keepo"] = "1904",
        ["Kapow"] = "133537",
        ["Shazam"] = "1000163",
        ["RipCheer"] = "1888470",
        ["BitBoss"] = "1855965",
        ["TriHard"] = "1202322",
        ["Jebaited"] = "114836",
        ["NinjaTroll"] = "6452",
        ["CopyThis"] = "1001169",
        ["ThanksGuys"] = "1000642",
        ["UnSane"] = "1001114",
        ["HSCerious"] = "489126",
        ["Hahasaurus"] = "1000026",
        ["Melted"] = "1102696",
        ["Stare"] = "1003173",
        ["Strawberry"] = "1770715",
        ["PogBones"] = "1151102",
        ["hyperSlur"] = "1264591",
        ["darkSlur"] = "1264590",
        ["angelThump"] = "10005",
        ["PizzaTime"] = "475605",
        ["popcorn"] = "1198242",
        ["EZ"] = "1887856",
        ["Clap"] = "1009733",
        ["BasedGod"] = "1454463",
        ["modLove"] = "1915811",
        ["pepeD"] = "239582",
        ["peepoHappy"] = "360606",
        ["peepoSad"] = "360610",
        ["FeelsOkayMan"] = "2309426",
        ["Comfy"] = "1040868",
        ["PagMan"] = "3020395",
        ["widePeepoHappy"] = "405143",
        ["widePeepoSad"] = "405145",
        ["widePeepoHug"] = "405142",
        ["peepoClap"] = "106695670",
        ["peepoLove"] = "212516",
        ["peepoJam"] = "212521",
        ["FeelsStrongMan"] = "1903",
        ["PagChomp"] = "3020396",
    };

    private static readonly HashSet<string> LowValueExact = new(StringComparer.OrdinalIgnoreCase)
    {
        "lol", "lmao", "lmfao", "gg", "ggs", "ez", "pog", "pogchamp", "kekw", "omegalul",
        "pepega", "monkas", "hi", "hello", "hey", "yo", "sup", "hype", "lets go", "let's go",
        "wow", "nice", "ok", "okay", "xd", "lul", "haha", "hahaha", "lolol", "f", "w", "l",
        "rip", "oof", "based", "facts", "true", "same", "real", "fr", "ngl", "imo", "bruh",
        "bro", "omg", "omfg", "wtf", "damn", "dang", "yep", "yup", "nope", "nah", "ayy",
    };

    private static readonly Regex RepeatCharsRegex = RepeatChars();

    private static readonly Dictionary<string, (string url, bool animated)> GlobalEmotes = new();
    private static readonly Dictionary<string, (string url, bool animated)> ChannelEmotes = new();
    private static readonly object EmoteLock = new();
    private const int MaxCachedEmotes = 4096;

    // A long session sees hundreds of channels' emotes; clearing beats growing without bound.
    private static void CacheEmote(Dictionary<string, (string url, bool animated)> cache, string name,
        (string url, bool animated) value)
    {
        lock (EmoteLock)
        {
            if (cache.Count >= MaxCachedEmotes && !cache.ContainsKey(name)) cache.Clear();
            cache[name] = value;
        }
    }
    private static string? _emoteCacheDir;

    private static readonly Regex TagPattern = TagRegex();
    private static readonly Regex WordPattern = WordRegex();

    public TwitchService(string channel, double threshold, Dictionary<string, string> bypass,
        FilterSettings filters, EventFlags eventFlags, RateMeter sharedRate, bool combined)
    {
        _channel = $"#{channel.ToLowerInvariant().Trim().TrimStart('#')}";
        _threshold = threshold;
        _bypass = bypass;
        _filters = filters;
        _eventFlags = eventFlags;
        _sharedRate = sharedRate;
        _combined = combined;
    }

    /// <summary>Applies live setting changes without reconnecting (C12).</summary>
    public void UpdateSettings(double threshold, Dictionary<string, string> bypass,
        FilterSettings filters, EventFlags eventFlags, bool combined)
    {
        _threshold = threshold;
        _bypass = bypass;
        _filters = filters;
        _eventFlags = eventFlags;
        _combined = combined;
    }

    public void Start()
    {
        if (IsRunning) return;
        _cts = new CancellationTokenSource();
        _joined = false;
        IsRunning = true;
        _ircThread = new Thread(IrcLoop) { IsBackground = true, Name = "TwitchIRC" };
        _ircThread.Start();
        _statsThread = new Thread(StatsLoop) { IsBackground = true, Name = "TwitchStats" };
        _statsThread.Start();
    }

    public void Stop()
    {
        IsRunning = false;
        _cts.Cancel();
        try { _stream?.Close(); } catch { }
        try { _tcp?.Close(); } catch { }
    }

    public void Dispose()
    {
        Stop();

        // The IRC and stats loops still read the token, so let both exit before the
        // source is disposed rather than throwing ObjectDisposedException at shutdown.
        try { _ircThread?.Join(2000); } catch { }
        try { _statsThread?.Join(2000); } catch { }
        _cts.Dispose();
    }

    private void StatsLoop()
    {
        while (IsRunning && !_cts.Token.IsCancellationRequested)
        {
            try { Thread.Sleep(1000); }
            catch { break; }

            var now = DateTime.UtcNow;
            double mps = CurrentMps(now);
            StatsUpdated?.Invoke(mps, mps >= _threshold);
        }
    }

    // Combined mode filters every platform on one shared window, so the gate label
    // and the filter use the same speed. Separate mode keeps the platform's own rate.
    internal double CurrentMps(DateTime now)
    {
        PruneOld(now);
        return _combined ? _sharedRate.Mps(now) : _msgTimes.Count / 5.0;
    }

    private void PruneOld(DateTime now)
    {
        while (_msgTimes.TryPeek(out var oldest) && (now - oldest).TotalSeconds > 5.0)
            _msgTimes.TryDequeue(out _);
    }

    private void RecordMessage()
    {
        var now = DateTime.UtcNow;
        _msgTimes.Enqueue(now);
        _sharedRate.Record(now);
        double mps = CurrentMps(now);
        StatsUpdated?.Invoke(mps, mps >= _threshold);
    }

    private void IrcLoop()
    {
        string channelName = _channel.TrimStart('#');

        if (GlobalEmotes.Count == 0)
        {
            var t = new Thread(() => DownloadGlobalEmotes()) { IsBackground = true, Name = "TwitchGlobalEmotes" };
            t.Start();
        }

        if (channelName.Length > 0)
        {
            var t = new Thread(() => DownloadChannelEmotes(channelName)) { IsBackground = true, Name = "TwitchChannelEmotes" };
            t.Start();
        }

        try
        {
            StatusChanged?.Invoke("Connecting...");
            _tcp = new TcpClient("irc.chat.twitch.tv", 6697);
            var ssl = new SslStream(_tcp.GetStream(), leaveInnerStreamOpen: false);
            ssl.AuthenticateAsClient("irc.chat.twitch.tv");
            _stream = ssl;

            string nick = $"justinfan{Random.Shared.Next(10000, 99999)}";
            SendRaw("CAP REQ :twitch.tv/tags twitch.tv/commands\r\n");
            SendRaw($"NICK {nick}\r\n");
            SendRaw($"JOIN {_channel}\r\n");
            Log($"Sent CAP, NICK {nick} and JOIN {_channel} over TLS");

            // Q6: the server's JOIN acknowledgement means connected, not the send.
            using var joinTimeout = new System.Threading.Timer(_ =>
            {
                if (!_joined) StatusChanged?.Invoke("No JOIN acknowledgement from Twitch");
            }, null, 10000, Timeout.Infinite);

            var buf = new StringBuilder();
            var readBuf = new byte[4096];

            while (IsRunning && !_cts.Token.IsCancellationRequested)
            {
                int bytesRead;
                try
                {
                    bytesRead = _stream.Read(readBuf, 0, readBuf.Length);
                }
                catch { break; }

                if (bytesRead == 0) break;

                buf.Append(Encoding.UTF8.GetString(readBuf, 0, bytesRead));
                string text = buf.ToString();
                int idx;
                while ((idx = text.IndexOf("\r\n", StringComparison.Ordinal)) >= 0)
                {
                    string line = text.Substring(0, idx);
                    text = text.Substring(idx + 2);
                    if (line.Length == 0) continue;

                    if (!_joined && line.Contains(" JOIN ", StringComparison.Ordinal))
                    {
                        _joined = true;
                        Log("Twitch acknowledged JOIN");
                        StatusChanged?.Invoke("Connected");
                    }

                    if (line.StartsWith("PING", StringComparison.Ordinal))
                    {
                        SendRaw("PONG :tmi.twitch.tv\r\n");
                        continue;
                    }

                    Dictionary<string, string> tags = new(StringComparer.OrdinalIgnoreCase);
                    string rest = line;
                    if (line.StartsWith('@'))
                    {
                        int spIdx = line.IndexOf(' ');
                        if (spIdx > 0)
                        {
                            string tagStr = line.Substring(1, spIdx - 1);
                            rest = line.Substring(spIdx + 1);
                            foreach (string part in tagStr.Split(';'))
                            {
                                int eq = part.IndexOf('=');
                                if (eq > 0)
                                    tags[part.Substring(0, eq)] = part.Substring(eq + 1);
                            }
                        }
                    }

                    if (IsCapLine(rest))
                    {
                        Log($"CAP raw: {line}");
                        continue;
                    }

                    if (rest.Contains("USERNOTICE", StringComparison.Ordinal))
                    {
                        Log($"USERNOTICE received (msg-id={tags.GetValueOrDefault("msg-id", "?")})");
                        HandleUserNotice(tags, rest);
                        continue;
                    }

                    if (rest.Contains("CLEARCHAT", StringComparison.Ordinal))
                    {
                        try
                        {
                            int colon = rest.IndexOf(':');
                            if (colon > 0)
                            {
                                string userDeleted = rest.Substring(colon + 1);
                                ModDelete?.Invoke(userDeleted);
                            }
                        }
                        catch { }
                        continue;
                    }

                    if (rest.Contains("CLEARMSG", StringComparison.Ordinal))
                    {
                        try
                        {
                            // A single-message delete names the message; only a timeout
                            // or ban clears every message by that user.
                            if (tags.TryGetValue("target-msg-id", out string targetId) && targetId.Length > 0)
                                MessageDeleted?.Invoke(targetId);
                            else
                            {
                                Match loginMatch = LoginRegex().Match(rest);
                                if (loginMatch.Success) ModDelete?.Invoke(loginMatch.Groups[1].Value);
                            }
                        }
                        catch { }
                        continue;
                    }

                    if (!rest.Contains("PRIVMSG", StringComparison.Ordinal)) continue;

                    string user = tags.TryGetValue("display-name", out var dn) ? dn : "User";
                    string content;
                    try
                    {
                        content = rest.Substring(rest.IndexOf("PRIVMSG") + 7);
                        int colonIdx = content.IndexOf(':');
                        content = colonIdx >= 0 ? content.Substring(colonIdx + 1) : "";
                    }
                    catch { content = ""; }

                    if (content.Contains("redeemed", StringComparison.OrdinalIgnoreCase))
                    {
                        try
                        {
                            Match m = RedeemPattern().Match(content);
                            string? reward = null;
                            if (m.Success)
                                reward = m.Groups["reward"].Value.Trim();
                            else
                            {
                                string[] parts = content.Split(new[] { "redeemed" }, 2, StringSplitOptions.None);
                                if (parts.Length > 1) reward = parts[1].Trim();
                            }

                            if (!string.IsNullOrEmpty(reward))
                            {
                                if (!SuppressRedeemHeuristics)
                                    RedeemReceived?.Invoke(user, reward, "");
                                continue;
                            }
                        }
                        catch { }
                    }

                    bool isAction = false;
                    try
                    {
                        Match am = ActionRegex().Match(content);
                        if (am.Success)
                        {
                            content = am.Groups[1].Value.Trim();
                            isAction = true;
                        }
                        else
                        {
                            if (content.StartsWith("\x01ACTION ", StringComparison.Ordinal))
                            {
                                content = content.TrimStart('\x01').TrimStart(' ').Trim();
                                isAction = true;
                            }
                            content = content.Replace("\x01", "");
                        }
                    }
                    catch { content = content.Replace("\x01", ""); }

                    RecordMessage();

                    if (tags.TryGetValue("bits", out string bits) && bits.Length > 0 && _eventFlags.ShowBits)
                    {
                        MessageReceived?.Invoke(FormatBits(user, int.TryParse(bits, out var b) ? b : 0, content.Trim()));
                        continue;
                    }

                    List<string> roles = new();
                    if (tags.TryGetValue("badges", out string badges))
                    {
                        if (badges.Contains("broadcaster")) roles.Add("broadcaster");
                        if (badges.Contains("mod")) roles.Add("mod");
                        if (badges.Contains("vip")) roles.Add("vip");
                        if (badges.Contains("subscriber")) roles.Add("sub");
                    }
                    if (tags.TryGetValue("mod", out string modVal) && modVal == "1" && !roles.Contains("mod"))
                        roles.Add("mod");
                    if (tags.TryGetValue("subscriber", out string subVal) && subVal == "1" && !roles.Contains("sub"))
                        roles.Add("sub");

                    if (tags.TryGetValue("first-msg", out string fm) && fm == "1" && _eventFlags.ShowFirstChat)
                    {
                        MessageReceived?.Invoke(FormatFirstChat(user, content.Trim()));
                        continue;
                    }

                    double currentMps = CurrentMps(DateTime.UtcNow);
                    if (ShouldShow(user, content, roles, currentMps))
                    {
                        string color;
                        if (!tags.TryGetValue("color", out color) || string.IsNullOrEmpty(color))
                            color = ChatMessage.GetUserColor(user);

                        content = FormatTwitchEmotes(content);
                        if (isAction) content = $"<i>{content}</i>";

                        // The message id lets a single-message delete remove just this one.
                        string id = tags.TryGetValue("id", out string messageId) && messageId.Length > 0
                            ? $"<span data-cg-msg='{messageId}' style='display:none'></span>"
                            : "";
                        string badgesHtml = BuildBadgesHtml(tags, roles);
                        string html = id + $"{GetPlatformBadgeHtml("twitch")}{badgesHtml}" +
                                       $"<span style='color:{color}'><b>{user}</b></span>: {content}";
                        MessageReceived?.Invoke(html);
                    }
                }

                buf.Clear();
                buf.Append(text);
            }
        }
        catch (Exception ex)
        {
            StatusChanged?.Invoke($"Error: {ex.Message}");
        }
        finally
        {
            try { _stream?.Close(); } catch { }
            try { _tcp?.Close(); } catch { }
            bool wasRunning = IsRunning;
            IsRunning = false;
            if (wasRunning)
            {
                StatusChanged?.Invoke("Disconnected");
                Disconnected?.Invoke();
            }
        }
    }

    private void SendRaw(string data)
    {
        if (_stream == null) return;
        byte[] bytes = Encoding.UTF8.GetBytes(data);
        try { _stream.Write(bytes, 0, bytes.Length); }
        catch { }
    }

    internal bool ShouldShow(string user, string msg, List<string> roles, double mps)
    {
        // Snapshot the live settings so one message is not filtered by a half-applied change.
        FilterSettings filters = _filters;
        Dictionary<string, string> bypass = _bypass;
        double threshold = _threshold;

        bool isFiltering = mps >= threshold;

        MessageFilter.Decision decision = MessageFilter.CheckUserAndWords(user, msg, filters, isFiltering);
        if (decision != MessageFilter.Decision.None) return decision == MessageFilter.Decision.Show;

        bool? roleResult = null;
        foreach (string role in roles)
        {
            if (bypass.TryGetValue(role, out string rule))
            {
                if (rule == "Always") return true;
                if (rule == "Never" && roleResult == null) roleResult = false;
            }
        }
        if (roleResult == false) return false;
        if (!isFiltering) return true;

        if (MessageFilter.AllowsQuestionOrLength(msg, filters)) return true;

        return IsSubstantive(msg.ToLowerInvariant());
    }

    private static bool IsSubstantive(string msgLower)
    {
        string stripped = msgLower.Trim();
        if (stripped.Length < 15)
        {
            if (LowValueExact.Contains(stripped)) return false;
            if (stripped.Contains('?')) return true;
            return false;
        }
        if (RepeatCharsRegex.IsMatch(stripped)) return false;
        var tokens = WordPattern.Matches(stripped);
        if (tokens.Count == 0) return false;
        int realWords = 0;
        foreach (Match t in tokens)
        {
            if (t.Value.Length >= 3) realWords++;
        }
        if ((double)realWords / tokens.Count < 0.4) return false;
        if (stripped.Contains('?')) return true;
        return realWords >= 4;
    }

    // The badges tag is the full set Twitch shows, in order: sub tier, bits,
    // prime, mod, ... Each one becomes the real image when its URL is known.
    private string BuildBadgesHtml(Dictionary<string, string> tags, List<string> roles)
    {
        if (!tags.TryGetValue("badges", out string badgeTag) || string.IsNullOrWhiteSpace(badgeTag))
            return RoleBadgesHtml(roles);

        var parts = new List<string>();
        foreach (var (set, version) in TwitchBadges.ParseTag(badgeTag))
        {
            string html = TwitchBadges.Html(set, version, BadgeUrl);
            if (html.Length > 0) parts.Add(html);
        }

        return parts.Count > 0 ? string.Concat(parts) : RoleBadgesHtml(roles);
    }

    private static string RoleBadgesHtml(List<string> roles)
    {
        var parts = new List<string>();
        if (roles.Contains("broadcaster")) parts.Add("<span style='color:#FF6B35;font-weight:bold'>[B]</span>");
        if (roles.Contains("mod")) parts.Add("<span style='color:#00AD03;font-weight:bold'>[M]</span>");
        if (roles.Contains("vip")) parts.Add("<span style='color:#FF69B4;font-weight:bold'>[V]</span>");
        if (roles.Contains("sub")) parts.Add("<span style='color:#FFD700;font-weight:bold'>[S]</span>");
        return parts.Count > 0 ? string.Join(" ", parts) + " " : "";
    }

    private void HandleUserNotice(Dictionary<string, string> tags, string rest)
    {
        tags.TryGetValue("msg-id", out string msgId);
        tags.TryGetValue("display-name", out string user);
        if (string.IsNullOrEmpty(user)) tags.TryGetValue("login", out user);
        if (string.IsNullOrEmpty(user)) user = "Someone";

        tags.TryGetValue("system-msg", out string sysMsg);
        sysMsg = (sysMsg ?? "").Replace("\\s", " ");

        string content = "";
        try
        {
            Match m = UsernoticeContentRegex().Match(rest);
            if (m.Success)
                content = m.Groups[1].Value.Trim();
            else
            {
                // The message text follows the colon after the USERNOTICE command.
                // The leading ":tmi.twitch.tv" colon is not a separator, and a notice
                // without a message has no separator at all.
                int noticeAt = rest.LastIndexOf("USERNOTICE", StringComparison.Ordinal);
                int colon = noticeAt >= 0 ? rest.IndexOf(':', noticeAt) : -1;
                if (colon >= 0) content = rest.Substring(colon + 1).Trim();
            }

            if (string.IsNullOrEmpty(content))
            {
                tags.TryGetValue("msg-param-message", out content);
                if (string.IsNullOrEmpty(content)) tags.TryGetValue("source-msg", out content);
            }

            if (!string.IsNullOrEmpty(content))
            {
                content = content.Replace("\\s", " ");
                content = HttpUtility.HtmlDecode(content) ?? content;
            }
        }
        catch { content = ""; }

        if (msgId == "raid" && _eventFlags.ShowRaids)
        {
            tags.TryGetValue("msg-param-viewerCount", out string vc);
            MessageReceived?.Invoke(FormatRaid(user, int.TryParse(vc, out var v) ? v : 0));
            return;
        }

        if ((msgId == "sub" || msgId == "resub") && _eventFlags.ShowSubs)
        {
            tags.TryGetValue("msg-param-cumulative-months", out string months);
            MessageReceived?.Invoke(FormatSub(user, int.TryParse(months, out var m2) ? m2 : 0, ""));
            return;
        }

        if (msgId == "subgift" && _eventFlags.ShowSubs)
        {
            tags.TryGetValue("msg-param-recipient-display-name", out string recipient);
            if (string.IsNullOrEmpty(recipient)) recipient = "someone";
            tags.TryGetValue("msg-param-months", out string months);
            MessageReceived?.Invoke(FormatSubgift(user, recipient, int.TryParse(months, out var m3) ? m3 : 0));
            return;
        }

        if ((msgId == "submysterygift" || msgId == "standardpayforward" || msgId == "communitypayforward") && _eventFlags.ShowSubs)
        {
            tags.TryGetValue("msg-param-mass-gift-count", out string gc);
            MessageReceived?.Invoke(FormatSubgiftBomb(user, int.TryParse(gc, out var g) ? g : 0));
            return;
        }

        if ((msgId == "announcement" || (tags.TryGetValue("source-msg-id", out string srcId) && srcId == "announcement")) && _eventFlags.ShowAnnouncements)
        {
            tags.TryGetValue("msg-param-color", out string color);
            if (string.IsNullOrEmpty(color)) color = "PRIMARY";
            string annText = !string.IsNullOrEmpty(content) ? content : (!string.IsNullOrEmpty(sysMsg) ? sysMsg : "Announcement");
            MessageReceived?.Invoke(FormatAnnouncement(user, annText, color));
            return;
        }

        // A shared watch streak arrives as msg-id=viewermilestone with
        // msg-param-category=watch-streak, not msg-id=watch-streak. This is the
        // only streak the app shows: the number Twitch posts.
        if (TwitchWatchStreak.TryParse(tags, content, out string streakUser, out int streakCount, out string streakMessage))
        {
            if (_eventFlags.ShowWatchStreaks)
                MessageReceived?.Invoke(TwitchWatchStreak.Format(streakUser, streakCount, streakMessage));
            return;
        }

        try
        {
            tags.TryGetValue("msg-param-reward-title", out string rewardTitle);
            tags.TryGetValue("msg-param-cost", out string cost);

            string lowerContent = (content ?? "").ToLowerInvariant();
            bool isRewardMsgid = !string.IsNullOrEmpty(msgId) && msgId.Contains("reward", StringComparison.OrdinalIgnoreCase);
            bool isRewardTag = !string.IsNullOrEmpty(rewardTitle);
            bool isRewardText = lowerContent.Contains("redeemed") || lowerContent.Contains("reward");

            string sourceMsgId = "";
            tags.TryGetValue("source-msg-id", out sourceMsgId);
            bool isSourceReward = !string.IsNullOrEmpty(sourceMsgId) && sourceMsgId.Contains("reward", StringComparison.OrdinalIgnoreCase);

            if (isRewardMsgid || isRewardTag || isRewardText || isSourceReward)
            {
                string reward = rewardTitle ?? "";
                if (string.IsNullOrEmpty(reward) && !string.IsNullOrEmpty(content))
                {
                    Match rm = RewardExtractRegex().Match(content);
                    if (rm.Success) reward = rm.Groups[1].Value.Trim();
                }
                if (string.IsNullOrEmpty(reward)) reward = "Reward";

                if (!SuppressRedeemHeuristics)
                    RedeemReceived?.Invoke(user, reward, cost ?? "");
                return;
            }
        }
        catch { }

        Log($"Unhandled USERNOTICE msg-id={msgId}");
    }

    private static string FormatTwitchEmotes(string text)
    {
        string origText = text;
        var entries = new List<(string name, string url)>();

        lock (EmoteLock)
        {
            foreach (var kv in GlobalEmotes) entries.Add((kv.Key, kv.Value.url));
            foreach (var kv in ChannelEmotes) entries.Add((kv.Key, kv.Value.url));
        }

        entries.Sort((a, b) => b.name.Length.CompareTo(a.name.Length));

        foreach (var entry in entries)
        {
            try
            {
                string pattern = $@"(?<!\S){Regex.Escape(entry.name)}(?!\S)";
                string repl = $"""<img src="{entry.url}" height="28" alt="{entry.name}"/>""";
                string newText = Regex.Replace(text, pattern, repl);
                if (newText != text) text = newText;
            }
            catch
            {
                if (text.Contains(entry.name))
                {
                    text = text.Replace(entry.name,
                        $"""<img src="{entry.url}" height="28" alt="{entry.name}"/>""");
                }
            }
        }

        return text;
    }

    private static string GetEmoteCacheDir()
    {
        lock (EmoteLock)
        {
            if (_emoteCacheDir == null)
            {
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                _emoteCacheDir = Path.Combine(appData, "ChatGate", "twitch_emotes");
                Directory.CreateDirectory(_emoteCacheDir);
            }
            return _emoteCacheDir;
        }
    }

    private async Task DownloadGlobalEmotes()
    {
        string cacheDir = GetEmoteCacheDir();
        int total = TwitchNativeGlobalEmotes.Count;
        int progress = 0;

        foreach (var kv in TwitchNativeGlobalEmotes)
        {
            string emoteName = kv.Key;
            string emoteId = kv.Value;

            string[] candidates =
            [
                $"https://static-cdn.jtvnw.net/emoticons/v2/{emoteId}/static/3.0",
                $"https://static-cdn.jtvnw.net/emoticons/v1/{emoteId}/1.0",
            ];

            string? chosen = null;
            foreach (string c in candidates)
            {
                try
                {
                    using var req = new HttpRequestMessage(HttpMethod.Head, c);
                    req.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0");
                    using var resp = await SharedHttp.SendAsync(req);
                    if (resp.IsSuccessStatusCode) { chosen = c; break; }
                }
                catch { }
            }
            chosen ??= candidates[0];

            CacheEmote(GlobalEmotes, emoteName, (chosen, false));
            progress++;
            EmoteProgress?.Invoke(progress, Math.Max(total, progress));
        }

        try
        {
            using var pageResp = await SharedHttp.GetAsync("https://twitchemotes.com/");
            pageResp.EnsureSuccessStatusCode();
            string html = await pageResp.Content.ReadAsStringAsync();

            var sectionMatch = TwitchEmotesSectionRegex().Match(html);
            if (sectionMatch.Success)
            {
                string section = sectionMatch.Groups[1].Value;
                var imgTags = ImgTagRegex().Matches(section);
                foreach (Match tag in imgTags)
                {
                    string? name = null;
                    string? src = null;
                    var mName = Regex.Match(tag.Value, @"data-regex=""([^""]+)""");
                    if (!mName.Success) mName = Regex.Match(tag.Value, @"data-regex='([^']+)'");
                    var mSrc = Regex.Match(tag.Value, @"src=""([^""]+)""");
                    if (!mSrc.Success) mSrc = Regex.Match(tag.Value, @"src='([^']+)'");
                    if (mName.Success) name = mName.Groups[1].Value;
                    if (mSrc.Success) src = mSrc.Groups[1].Value;

                    if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(src))
                    {
                        if (src.StartsWith("//")) src = "https:" + src;
                        bool animated = src.EndsWith(".gif", StringComparison.OrdinalIgnoreCase);
                        CacheEmote(GlobalEmotes, name, (src, animated));
                    }
                }
            }
        }
        catch { }

        try
        {
            using var bttvResp = await SharedHttp.GetAsync("https://api.betterttv.net/3/cached/emotes/global");
            bttvResp.EnsureSuccessStatusCode();
            string bttvJson = await bttvResp.Content.ReadAsStringAsync();
            int bttvCount = 0;
            using var doc = System.Text.Json.JsonDocument.Parse(bttvJson);
            foreach (var emote in doc.RootElement.EnumerateArray())
            {
                string? id = emote.TryGetProperty("id", out var idProp) ? idProp.GetString() : null;
                string? name = emote.TryGetProperty("code", out var codeProp) ? codeProp.GetString() : null;
                bool animated = emote.TryGetProperty("animated", out var animProp) && animProp.GetBoolean();
                if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(name)) continue;

                string url = animated
                    ? $"https://cdn.betterttv.net/emote/{id}/3x.gif"
                    : $"https://cdn.betterttv.net/emote/{id}/3x.png";

                CacheEmote(GlobalEmotes, name, (url, animated));
                bttvCount++;
                total++;
                progress++;
                EmoteProgress?.Invoke(progress, total);
            }
        }
        catch { }
    }

    private static void DownloadChannelEmotes(string channelName)
    {
        try
        {
            string cacheDir = GetEmoteCacheDir();
            string channelCacheDir = Path.Combine(cacheDir, channelName.ToLowerInvariant());
            Directory.CreateDirectory(channelCacheDir);

            using var req1 = new HttpRequestMessage(HttpMethod.Get, $"https://api.ivr.fi/v2/twitch/user?login={channelName}");
            req1.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36");
            using var resp1 = SharedHttp.SendAsync(req1).GetAwaiter().GetResult();
            resp1.EnsureSuccessStatusCode();
            string userIdJson = resp1.Content.ReadAsStringAsync().GetAwaiter().GetResult();

            string? userId = null;
            using var idDoc = System.Text.Json.JsonDocument.Parse(userIdJson);
            if (idDoc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Array && idDoc.RootElement.GetArrayLength() > 0)
                userId = idDoc.RootElement[0].TryGetProperty("id", out var idProp) ? idProp.GetString() : null;

            if (string.IsNullOrEmpty(userId)) return;

            var req2 = new HttpRequestMessage(HttpMethod.Get, $"https://twitchemotes.com/channels/{userId}");
            req2.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/91.0.4472.124 Safari/537.36");
            req2.Headers.TryAddWithoutValidation("Accept", "text/html,application/xhtml+xml,application/xml;q=0.9,image/webp,*/*;q=0.8");
            using var resp2 = SharedHttp.SendAsync(req2).GetAwaiter().GetResult();
            resp2.EnsureSuccessStatusCode();
            string html = resp2.Content.ReadAsStringAsync().GetAwaiter().GetResult();

            var matches = new List<Match>(ChannelEmotePatternRegex().Matches(html));
            if (matches.Count < 10)
            {
                var matches2 = ChannelEmotePattern2Regex().Matches(html);
                foreach (Match m2 in matches2)
                {
                    matches.Add(m2);
                }
            }

            lock (EmoteLock) ChannelEmotes.Clear();

            foreach (Match match in matches)
            {
                if (match.Groups.Count < 3) continue;
                string imgUrl = match.Groups[1].Value;
                string emoteName = match.Groups[2].Value;

                bool isAnimated = imgUrl.ToLowerInvariant().Contains("animated") ||
                                  imgUrl.Contains("/animated/", StringComparison.OrdinalIgnoreCase) ||
                                  imgUrl.EndsWith(".gif", StringComparison.OrdinalIgnoreCase);

                string ext = isAnimated ? "gif" : "png";
                string localFilename = Path.Combine(channelCacheDir, $"{emoteName}.{ext}");

                if (!File.Exists(localFilename))
                {
                    try
                    {
                        using var imgResp = SharedHttp.GetAsync(imgUrl).GetAwaiter().GetResult();
                        imgResp.EnsureSuccessStatusCode();
                        byte[] bytes = imgResp.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
                        File.WriteAllBytes(localFilename, bytes);
                    }
                    catch { continue; }
                }

                CacheEmote(ChannelEmotes, emoteName, (imgUrl, isAnimated));
            }
        }
        catch { }
    }

    // -- Static format methods --

    public static string FormatRaid(string fromUser, int viewerCount)
    {
        return $"<span style='background-color:#9146FF22; border-left:3px solid #9146FF; padding:2px 6px;'>" +
               $"\U0001f6a8 <b style='color:#9146FF'>{HttpUtility.HtmlEncode(fromUser)}</b> is raiding with " +
               $"<b style='color:#FFD700'>{viewerCount}</b> viewers!</span>";
    }

    public static string FormatSub(string user, int months, string msg = "")
    {
        string baseStr = $"<span style='background-color:#FFD70022; border-left:3px solid #FFD700; padding:2px 6px;'>" +
                         $"\u2b50 <b style='color:#FFD700'>{HttpUtility.HtmlEncode(user)}</b> subscribed";
        if (months > 1) baseStr += $" (<b>{months} months</b>)";
        if (!string.IsNullOrEmpty(msg)) baseStr += $" \u2014 {HttpUtility.HtmlEncode(msg)}";
        return baseStr + "</span>";
    }

    public static string FormatSubgift(string gifter, string recipient, int months = 0)
    {
        string result = $"<span style='background-color:#FFD70022; border-left:3px solid #FFD700; padding:2px 6px;'>" +
                        $"\U0001f381 <b style='color:#FFD700'>{HttpUtility.HtmlEncode(gifter)}</b> gifted a sub to " +
                        $"<b style='color:#FFD700'>{HttpUtility.HtmlEncode(recipient)}</b>";
        if (months > 0) result += $" ({months} months)";
        return result + "</span>";
    }

    public static string FormatSubgiftBomb(string gifter, int count)
    {
        return $"<span style='background-color:#FFD70022; border-left:3px solid #FFD700; padding:2px 6px;'>" +
               $"\U0001f381 <b style='color:#FFD700'>{HttpUtility.HtmlEncode(gifter)}</b> gifted " +
               $"<b style='color:#FFD700'>{count}</b> subs to the community!</span>";
    }

    public static string FormatAnnouncement(string user, string msg, string color = "PRIMARY")
    {
        var colorMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["PRIMARY"] = "#9146FF",
            ["BLUE"] = "#4da6ff",
            ["GREEN"] = "#00e5cb",
            ["ORANGE"] = "#ff9a00",
            ["PURPLE"] = "#9146FF",
        };
        colorMap.TryGetValue(color.ToUpperInvariant(), out string c);
        c ??= "#9146FF";

        return $"<span style='background-color:{c}22; border-left:3px solid {c}; padding:2px 6px;'>" +
               $"\U0001f4e2 <b style='color:{c}'>{HttpUtility.HtmlEncode(user)}</b>: {HttpUtility.HtmlEncode(msg)}</span>";
    }

    public static string FormatBits(string user, int bits, string msg = "")
    {
        string result = $"<span style='background-color:#ff69b422; border-left:3px solid #ff69b4; padding:2px 6px;'>" +
                        $"\U0001f48e <b style='color:#ff69b4'>{HttpUtility.HtmlEncode(user)}</b> cheered " +
                        $"<b style='color:#ff69b4'>{bits} bits</b>";
        if (!string.IsNullOrEmpty(msg)) result += $" \u2014 {HttpUtility.HtmlEncode(msg)}";
        return result + "</span>";
    }

    public static string FormatFirstChat(string user, string msg)
    {
        return $"<span style='background-color:#00e5cb22; border-left:3px solid #00e5cb; padding:2px 6px;'>" +
               $"\U0001f44b <b style='color:#00e5cb'>First chat!</b> " +
               $"<b style='color:#00e5cb'>{HttpUtility.HtmlEncode(user)}</b>: {HttpUtility.HtmlEncode(msg)}</span>";
    }

    public static string GetPlatformBadgeHtml(string platform)
    {
        return platform.ToLowerInvariant() switch
        {
            "twitch" => "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 24 24' width='12' height='12' style='vertical-align:middle;'>" +
                        "<path fill='#9146FF' d='M11.571 4.714h1.715v5.143H11.57zm4.715 0H18v5.143h-1.714zM6 0L1.714 4.286v15.428h5.143V24l4.286-4.286h3.428L22.286 12V0zm14.571 11.143l-3.428 3.428h-3.429l-3 3v-3H6.857V1.714h13.714z'/></svg> ",
            "youtube" => "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 24 24' width='12' height='12' style='vertical-align:middle;'>" +
                         "<path fill='#FF0000' d='M23.495 6.205a3.007 3.007 0 0 0-2.088-2.088c-1.87-.501-9.396-.501-9.396-.501s-7.507-.01-9.396.501A3.007 3.007 0 0 0 .527 6.205a31.247 31.247 0 0 0-.522 5.805 31.247 31.247 0 0 0 .522 5.783 3.007 3.007 0 0 0 2.088 2.088c1.868.502 9.396.502 9.396.502s7.506 0 9.396-.502a3.007 3.007 0 0 0 2.088-2.088 31.247 31.247 0 0 0 .5-5.783 31.247 31.247 0 0 0-.5-5.805zM9.609 15.601V8.408l6.264 3.602z'/></svg> ",
            "kick" => "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 24 24' width='12' height='12' style='vertical-align:middle;'>" +
                      "<path fill='#00D084' d='M5 2h14v20H5V2zm2 2v16h10V4H7zm2 2h6v2H9V6zm0 4h6v2H9v-2zm0 4h4v2H9v-2z'/></svg> ",
            "tiktok" => "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 24 24' width='12' height='12' style='vertical-align:middle;'>" +
                        "<path fill='#000000' d='M19.59 6.69a4.83 4.83 0 0 1-3.77-4.25V2h-3.45v12.12a2.84 2.84 0 0 1-2.96 2.82 2.88 2.88 0 0 1-2.96-2.6H5.07a5.78 5.78 0 0 0 5.87 5.55 5.75 5.75 0 0 0 5.75-5.75V9.7a7.4 7.4 0 0 0 4.54-4.09h-3.66z'/></svg> ",
            _ => "",
        };
    }

    // -- Compiled regex helpers --

    [GeneratedRegex(@"(.)\1{4,}")]
    private static partial Regex RepeatChars();

    [GeneratedRegex(@"@\S+")]
    private static partial Regex TagRegex();

    [GeneratedRegex(@"\b\w+\b")]
    private static partial Regex WordRegex();

    [GeneratedRegex(@"login=([^;\s]+)")]
    private static partial Regex LoginRegex();

    [GeneratedRegex(@"USERNOTICE[^:]*:(.*)$", RegexOptions.RightToLeft)]
    private static partial Regex UsernoticeContentRegex();

    [GeneratedRegex(@"\x01ACTION\s*(.*)\x01$", RegexOptions.Singleline)]
    private static partial Regex ActionRegex();

    [GeneratedRegex(@"(?<user>[^\s:]+)\s+redeemed\s+(?<reward>[^\(\n]+)", RegexOptions.IgnoreCase)]
    private static partial Regex RedeemPattern();

    [GeneratedRegex(@"(?:redeemed|reward)[:\s]+(.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex RewardExtractRegex();

    [GeneratedRegex(@"<img[\s\S]*?src=""(https://static-cdn\.jtvnw\.net/emoticons/v[12]/[^""]+)""[\s\S]*?data-regex=""([^""]+)""")]
    private static partial Regex ChannelEmotePatternRegex();

    [GeneratedRegex(@"<img[\s\S]*?data-regex=""([^""]+)""[\s\S]*?src=""(https://static-cdn\.jtvnw\.net/emoticons/v[12]/[^""]+)""")]
    private static partial Regex ChannelEmotePattern2Regex();

    [GeneratedRegex(@"<h3[^>]*>\s*Global Emotes\s*</h3>([\s\S]+?)(<h3|<footer)", RegexOptions.IgnoreCase)]
    private static partial Regex TwitchEmotesSectionRegex();

    [GeneratedRegex(@"<img[^>]+>")]
    private static partial Regex ImgTagRegex();
}
