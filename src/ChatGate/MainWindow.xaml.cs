using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ChatGate.Models;
using ChatGate.Services;

namespace ChatGate;

public partial class MainWindow : Window
{
    private const string CurrentVersion = "1.0.0";
    private static readonly int[] ReconnectDelays = [5, 15, 30, 60, 120];

    private static readonly string LogFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ChatGate", "debug.log");

    private static void Log(string msg)
    {
        try { File.AppendAllText(LogFile, $"[{DateTime.Now:HH:mm:ss.fff}] {msg}\n"); } catch { }
    }

    private readonly AppSettings _settings;
    private readonly OverlayHost _overlay;
    private readonly TTSService _tts;
    private readonly PythonBridge _python;

    private TwitchService? _twitch;
    private readonly TwitchAuthService _twitchAuth;
    private TwitchEventSubService? _twitchEventSub;
    private TwitchToken? _twitchToken;
    private TwitchUser? _twitchUser;
    private bool _twitchAuthBusy;
    private bool _twitchRedeemsStarting;
    private Task? _twitchRedeemsInitTask;
    private CancellationTokenSource? _twitchAuthCts;
    private KickService? _kick;

    private bool _isDarkMode = true;
    private bool _overlayActive;
    private bool _forceClose;
    private string? _latestTag;
    private string? _latestUrl;
    private bool _loadingSettings = true;

    // Reconnect state per platform
    private int _twitchReconnectAttempt;
    private readonly DispatcherTimer _twitchReconnectTimer = new();
    private string _lastTwitchChannel = "";

    private int _ytReconnectAttempt;
    private readonly DispatcherTimer _ytReconnectTimer = new();
    private string _lastYtHandle = "";

    private int _kickReconnectAttempt;
    private readonly DispatcherTimer _kickReconnectTimer = new();
    private string _lastKickChannel = "";

    private int _tiktokReconnectAttempt;
    private readonly DispatcherTimer _tiktokReconnectTimer = new();
    private string _lastTiktokHandle = "";

    // MPS tracking
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, double> _pendingMps = new()
    {
        ["twitch"] = 0, ["youtube"] = 0, ["kick"] = 0, ["tiktok"] = 0
    };
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _pendingFiltering = new()
    {
        ["twitch"] = false, ["youtube"] = false, ["kick"] = false, ["tiktok"] = false
    };
    private readonly DispatcherTimer _mpsFlushTimer = new();
    private readonly TrayIconService _trayIcon = new();

    // Bubble list state
    private readonly List<string> _alwaysBlockWords = [];
    private readonly List<string> _volumeBlockWords = [];
    private readonly List<string> _userWhitelist = [];
    private readonly List<string> _userBlacklist = [];
    private readonly List<string> _ttsNicknames = [];
    private readonly List<string> _ttsBlacklist = [];

    public MainWindow()
    {
        Log("MainWindow constructor: START");
        InitializeComponent();
        Log("MainWindow constructor: InitializeComponent done");

        _settings = SettingsService.Load();
        Log($"MainWindow constructor: Settings loaded, TwitchChannel='{_settings.TwitchChannel}'");

        _isDarkMode = _settings.DarkMode;

        Log("MainWindow constructor: Creating OverlayHost...");
        _overlay = new OverlayHost();
        _overlay.ShowLinkPreviews = _settings.ShowLinkPreviews;
        Log("MainWindow constructor: OverlayHost created");

        _tts = new TTSService();
        _python = new PythonBridge();
        _twitchAuth = new TwitchAuthService(TwitchConfig.ClientId);

        _python.MessageReceived += OnMessageReceived;
        _python.StatsUpdated += (platform, mps, f) => UpdateStats(platform, mps, f);
        _python.StatusChanged += (platform, s) => Dispatcher.BeginInvoke(() =>
        {
            var label = platform.Equals("tiktok", StringComparison.OrdinalIgnoreCase)
                ? TiktokStatusLabel
                : YoutubeStatusLabel;
            label.Text = s.ToUpper();
        });
        _python.Disconnected += platform => Dispatcher.BeginInvoke(() =>
        {
            // A sidecar exit belongs to the tab that owns it.
            if (platform.Equals("tiktok", StringComparison.OrdinalIgnoreCase)) OnTiktokDisconnected();
            else OnYtDisconnected();
        });

        // Timer setup
        _twitchReconnectTimer.Tick += (_, _) => { _twitchReconnectTimer.Stop(); DoIrcReconnect(); };
        _twitchReconnectTimer.Interval = TimeSpan.FromSeconds(1);
        _ytReconnectTimer.Tick += (_, _) => { _ytReconnectTimer.Stop(); DoYtReconnect(); };
        _ytReconnectTimer.Interval = TimeSpan.FromSeconds(1);
        _kickReconnectTimer.Tick += (_, _) => { _kickReconnectTimer.Stop(); DoKickReconnect(); };
        _kickReconnectTimer.Interval = TimeSpan.FromSeconds(1);
        _tiktokReconnectTimer.Tick += (_, _) => { _tiktokReconnectTimer.Stop(); DoTiktokReconnect(); };
        _tiktokReconnectTimer.Interval = TimeSpan.FromSeconds(1);

        _mpsFlushTimer.Tick += (_, _) => FlushMpsUi();
        _mpsFlushTimer.Interval = TimeSpan.FromSeconds(1);

        Loaded += OnLoaded;
        Closing += OnClosing;
        StateChanged += OnStateChanged;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Log("OnLoaded: START");
        try
        {
        SetupTrayIcon();
        Log("OnLoaded: TrayIcon setup done");

        _loadingSettings = true;
        ApplySettingsToUi();
        _loadingSettings = false;
        Log("OnLoaded: Settings applied to UI");

        // Wire up save-on-change for all settings controls
        MinimizeToTrayCheck.Checked += (_, _) => { if (!_loadingSettings) SaveSettings(); };
        MinimizeToTrayCheck.Unchecked += (_, _) => { if (!_loadingSettings) SaveSettings(); };
        CombinedMpsCheck.Checked += (_, _) => { if (!_loadingSettings) SaveSettings(); };
        CombinedMpsCheck.Unchecked += (_, _) => { if (!_loadingSettings) SaveSettings(); };
        ShowLinkPreviewsCheck.Checked += (_, _) => { if (!_loadingSettings) { _overlay.ShowLinkPreviews = true; SaveSettings(); } };
        ShowLinkPreviewsCheck.Unchecked += (_, _) => { if (!_loadingSettings) { _overlay.ShowLinkPreviews = false; SaveSettings(); } };
        EnableMetricsCheck.Checked += (_, _) => { if (!_loadingSettings) SaveSettings(); };
        EnableMetricsCheck.Unchecked += (_, _) => { if (!_loadingSettings) SaveSettings(); };
        CustomizeAllowQuestions.Checked += (_, _) => { if (!_loadingSettings) SaveSettings(); };
        CustomizeAllowQuestions.Unchecked += (_, _) => { if (!_loadingSettings) SaveSettings(); };

        OpacitySlider.ValueChanged += (_, _) => { if (!_loadingSettings) { OpacityValueLabel.Text = $"{(int)OpacitySlider.Value}%"; _overlay.SetStyle(_settings.FontSize, OpacitySlider.Value / 100.0); SaveSettings(); } };
        FontSizeSpinner.ValueChanged += (_, _) => { if (!_loadingSettings) { _settings.FontSize = (int)FontSizeSpinner.Value; _overlay.SetStyle((int)FontSizeSpinner.Value, OpacitySlider.Value / 100.0); SaveSettings(); } };
        MpsSpinner.ValueChanged += (_, _) => { if (!_loadingSettings) SaveSettings(); };
        TtsMinWords.ValueChanged += TtsMinWords_Changed;
        CustomizeMinWords.ValueChanged += (_, _) => { if (!_loadingSettings) SaveSettings(); };

        // Twitch event checkboxes
        foreach (var cb in new[] { TwitchShowRaids, TwitchShowSubs, TwitchShowBits, TwitchShowAnnouncements, TwitchShowWatchStreaks, TwitchShowFirstChat })
        {
            cb.Checked += (_, _) => { if (!_loadingSettings) SaveSettings(); };
            cb.Unchecked += (_, _) => { if (!_loadingSettings) SaveSettings(); };
        }

        // Bypass combos
        foreach (var combo in new ComboBox[] { TwitchBypassBroadcaster, TwitchBypassMod, TwitchBypassVip, TwitchBypassSub, YoutubeBypassMember, YoutubeBypassSubscriber, KickBypassVerified, TiktokBypassFollower })
        {
            combo.SelectionChanged += (_, _) => { if (!_loadingSettings) SaveSettings(); };
        }

        _overlay.Window.Left = _settings.PosX;
        _overlay.Window.Top = _settings.PosY;
        _overlay.Window.Width = _settings.Width;
        _overlay.Window.Height = _settings.Height;
        _overlay.SetStyle(_settings.FontSize, _settings.Opacity / 100.0);

        VersionLabel.Text = $"v{CurrentVersion}";
        ApplyTheme();
        HotkeyService.Register(this);
        HotkeyService.Hook(this, ToggleOverlay);

        _mpsFlushTimer.Start();

        _ = CheckUpdateAsync();
        _twitchRedeemsInitTask = InitializeTwitchRedeemsAsync();
        Log("OnLoaded: DONE");
        }
        catch (Exception ex) { Log($"OnLoaded EXCEPTION: {ex}"); throw; }
    }

    private void SetupTrayIcon()
    {
        var iconPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Resources", "ChatGate.ico");
        _trayIcon.Create(this, "ChatGate", iconPath);
        _trayIcon.DoubleClicked += ShowFromTray;
        _trayIcon.RightClicked += ShowTrayMenu;
    }

    private void ShowTrayMenu()
    {
        var menu = new ContextMenu { Placement = PlacementMode.Mouse };

        var show = new MenuItem { Header = "Show ChatGate" };
        show.Click += (_, _) => ShowFromTray();

        var quit = new MenuItem { Header = "Quit ChatGate" };
        quit.Click += (_, _) => QuitFromTray();

        menu.Items.Add(show);
        menu.Items.Add(new Separator());
        menu.Items.Add(quit);
        menu.IsOpen = true;
    }

    private void QuitFromTray()
    {
        _forceClose = true;
        try { Close(); }
        catch (Exception ex) { Log($"QuitFromTray EXCEPTION: {ex}"); }
        Application.Current.Shutdown();
    }

    private void ShowFromTray()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
        _trayIcon.SetVisible(false);
    }

    private void OnStateChanged(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Minimized && _settings.MinimizeToTray)
        {
            Hide();
            _trayIcon.SetVisible(true);
            _trayIcon.ShowBalloon("ChatGate", "Minimized to tray. Double-click to restore.");
        }
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        SaveSettings();

        if (_settings.MinimizeToTray && !_forceClose)
        {
            e.Cancel = true;
            WindowState = WindowState.Minimized;
            Hide();
            _trayIcon.SetVisible(true);
            _trayIcon.ShowBalloon("ChatGate", "Minimized to tray. Right-click the tray icon and choose Quit to exit.");
            return;
        }

        _trayIcon.Dispose();
        StopAllThreads();
        _overlay.Dispose();
        _tts.Dispose();
        _python.Dispose();
        try { HotkeyService.Unregister(this); } catch { }
    }

    // ═══════════════ SETTINGS ═══════════════

    private void ApplySettingsToUi()
    {
        TwitchChannelInput.Text = _settings.TwitchChannel;
        YoutubeHandleInput.Text = _settings.YtHandle;
        KickChannelInput.Text = _settings.KickChannel;
        TiktokHandleInput.Text = _settings.TiktokHandle;

        MpsSpinner.Value = _settings.Mps;
        FontSizeSpinner.Value = _settings.FontSize;
        OpacitySlider.Value = _settings.Opacity;
        OpacityValueLabel.Text = $"{_settings.Opacity}%";
        CombinedMpsCheck.IsChecked = _settings.CombinedMps;
        MinimizeToTrayCheck.IsChecked = _settings.MinimizeToTray;
        ShowLinkPreviewsCheck.IsChecked = _settings.ShowLinkPreviews;
        EnableMetricsCheck.IsChecked = _settings.Metrics;

        SetBypassCombo(TwitchBypassBroadcaster, _settings.BypassBroadcaster);
        SetBypassCombo(TwitchBypassMod, _settings.BypassMod);
        SetBypassCombo(TwitchBypassVip, _settings.BypassVip);
        SetBypassCombo(TwitchBypassSub, _settings.BypassSub);
        SetBypassCombo(YoutubeBypassMember, _settings.BypassYtMember);
        SetBypassCombo(YoutubeBypassSubscriber, _settings.BypassYtSubscriber);
        SetBypassCombo(KickBypassVerified, _settings.BypassKickVerified);
        SetBypassCombo(TiktokBypassFollower, _settings.BypassTiktokFollower);

        TwitchShowRaids.IsChecked = _settings.ShowRaids;
        TwitchShowSubs.IsChecked = _settings.ShowSubs;
        TwitchShowBits.IsChecked = _settings.ShowBits;
        TwitchShowAnnouncements.IsChecked = _settings.ShowAnnouncements;
        TwitchShowWatchStreaks.IsChecked = _settings.ShowWatchStreaks;
        TwitchShowFirstChat.IsChecked = _settings.ShowFirstChat;

        CustomizeMinWords.Value = _settings.MinWords;
        CustomizeAllowQuestions.IsChecked = _settings.AllowQuestions;
        TtsReadMessages.IsChecked = _settings.TtsReadMessages;
        TtsMinWords.Value = _settings.TtsMinWords;

        foreach (var w in _settings.AlwaysBlockWords) AddBubbleItem(AlwaysBlockItems, _alwaysBlockWords, w);
        foreach (var w in _settings.VolumeBlockWords) AddBubbleItem(VolumeBlockItems, _volumeBlockWords, w);
        foreach (var w in _settings.UserWhitelist) AddBubbleItem(UserWhitelistItems, _userWhitelist, w);
        foreach (var w in _settings.UserBlacklist) AddBubbleItem(UserBlacklistItems, _userBlacklist, w);
        foreach (var w in _settings.TtsUserNicknames) AddBubbleItem(TtsNicknameItems, _ttsNicknames, w);
        foreach (var w in _settings.TtsUserBlacklist) AddBubbleItem(TtsBlacklistItems, _ttsBlacklist, w);

        _tts.Enabled = _settings.TtsReadMessages;
        _tts.MinWords = _settings.TtsMinWords;
        _tts.Blacklist = new HashSet<string>(_settings.TtsUserBlacklist, StringComparer.OrdinalIgnoreCase);
        _tts.Nicknames = ParseNicknames(_settings.TtsUserNicknames);
    }

    private static void SetBypassCombo(ComboBox combo, string value)
    {
        int idx = combo.Items.IndexOf(value);
        if (idx >= 0) combo.SelectedIndex = idx;
    }

    private void SaveSettings()
    {
        if (_loadingSettings) return;

        _settings.TwitchChannel = TwitchChannelInput.Text;
        _settings.YtHandle = YoutubeHandleInput.Text;
        _settings.KickChannel = KickChannelInput.Text;
        _settings.TiktokHandle = TiktokHandleInput.Text;

        _settings.Mps = MpsSpinner.Value;
        _settings.FontSize = (int)FontSizeSpinner.Value;
        _settings.Opacity = (int)OpacitySlider.Value;
        _settings.CombinedMps = CombinedMpsCheck.IsChecked == true;
        _settings.MinimizeToTray = MinimizeToTrayCheck.IsChecked == true;
        _settings.ShowLinkPreviews = ShowLinkPreviewsCheck.IsChecked == true;
        _settings.Metrics = EnableMetricsCheck.IsChecked == true;

        _settings.BypassBroadcaster = GetBypassText(TwitchBypassBroadcaster);
        _settings.BypassMod = GetBypassText(TwitchBypassMod);
        _settings.BypassVip = GetBypassText(TwitchBypassVip);
        _settings.BypassSub = GetBypassText(TwitchBypassSub);
        _settings.BypassYtMember = GetBypassText(YoutubeBypassMember);
        _settings.BypassYtSubscriber = GetBypassText(YoutubeBypassSubscriber);
        _settings.BypassKickVerified = GetBypassText(KickBypassVerified);
        _settings.BypassTiktokFollower = GetBypassText(TiktokBypassFollower);

        _settings.ShowRaids = TwitchShowRaids.IsChecked == true;
        _settings.ShowSubs = TwitchShowSubs.IsChecked == true;
        _settings.ShowBits = TwitchShowBits.IsChecked == true;
        _settings.ShowAnnouncements = TwitchShowAnnouncements.IsChecked == true;
        _settings.ShowWatchStreaks = TwitchShowWatchStreaks.IsChecked == true;
        _settings.ShowFirstChat = TwitchShowFirstChat.IsChecked == true;

        _settings.MinWords = (int)CustomizeMinWords.Value;
        _settings.AllowQuestions = CustomizeAllowQuestions.IsChecked == true;
        _settings.TtsReadMessages = TtsReadMessages.IsChecked == true;
        _settings.TtsMinWords = (int)TtsMinWords.Value;

        _settings.AlwaysBlockWords = [.. _alwaysBlockWords];
        _settings.VolumeBlockWords = [.. _volumeBlockWords];
        _settings.UserWhitelist = [.. _userWhitelist];
        _settings.UserBlacklist = [.. _userBlacklist];
        _settings.TtsUserNicknames = [.. _ttsNicknames];
        _settings.TtsUserBlacklist = [.. _ttsBlacklist];

        _settings.DarkMode = _isDarkMode;

        try
        {
            _settings.PosX = (int)_overlay.Window.Left;
            _settings.PosY = (int)_overlay.Window.Top;
            _settings.Width = (int)_overlay.Window.Width;
            _settings.Height = (int)_overlay.Window.Height;
        } catch { }

        SettingsService.Save(_settings);
        ApplyLiveSettings();
    }

    private static string GetBypassText(ComboBox combo) =>
        combo.SelectedItem is ComboBoxItem item ? item.Content.ToString() ?? "Normal" : "Normal";

    private Dictionary<string, string> BuildTwitchBypass() => new()
    {
        ["broadcaster"] = GetBypassText(TwitchBypassBroadcaster),
        ["mod"] = GetBypassText(TwitchBypassMod),
        ["vip"] = GetBypassText(TwitchBypassVip),
        ["sub"] = GetBypassText(TwitchBypassSub),
    };

    private EventFlags BuildTwitchEvents() => new()
    {
        ShowRaids = TwitchShowRaids.IsChecked == true,
        ShowSubs = TwitchShowSubs.IsChecked == true,
        ShowBits = TwitchShowBits.IsChecked == true,
        ShowAnnouncements = TwitchShowAnnouncements.IsChecked == true,
        ShowFirstChat = TwitchShowFirstChat.IsChecked == true,
        ShowWatchStreaks = TwitchShowWatchStreaks.IsChecked == true,
    };

    // C12: settings changes reach the live connections without reconnecting.
    private void ApplyLiveSettings()
    {
        var filters = _settings.ToFilterSettings();
        _twitch?.UpdateSettings(MpsSpinner.Value, BuildTwitchBypass(), filters, BuildTwitchEvents());
        _kick?.UpdateSettings(MpsSpinner.Value, GetBypassText(KickBypassVerified), filters);
    }

    // ═══════════════ CENTRAL MESSAGE HANDLER (ALL PLATFORMS) ═══════════════

    private void OnMessageReceived(string html)
    {
        Log($"OnMessageReceived: html={html}");
        Dispatcher.BeginInvoke(() =>
        {
            try
            {
                _overlay.AddMessage(html);

                if (_tts.Enabled)
                {
                    var userMatch = Regex.Match(html, @"<b>([^<]+)</b>");
                    if (userMatch.Success)
                    {
                        string username = userMatch.Groups[1].Value;
                        string plainText = Regex.Replace(html, @"<[^>]+>", "");
                        plainText = string.Join(" ", plainText.Split(' ', StringSplitOptions.RemoveEmptyEntries));

                        int usernameIdx = plainText.IndexOf(username, StringComparison.Ordinal);
                        if (usernameIdx >= 0)
                            plainText = plainText[(usernameIdx + username.Length)..].Trim();

                        if (!string.IsNullOrWhiteSpace(plainText))
                            _tts.Enqueue(username, plainText);
                    }
                }
            }
            catch (Exception ex) { Log($"OnMessageReceived UI handler EXCEPTION: {ex}"); }
        });
    }

    // ═══════════════ TWITCH ═══════════════

    private async void TwitchConnectBtn_Click(object sender, RoutedEventArgs e)
    {
        Log("TwitchConnectBtn_Click: START");
        try
        {
            SaveSettings();
            _twitchReconnectAttempt = 0;
            _lastTwitchChannel = TwitchChannelInput.Text.Trim();
            Log($"  channel='{_lastTwitchChannel}'");
            _twitchReconnectTimer.Stop();
            if (_twitchEventSub != null) await StopRedeemsAsync();
            LaunchIrc();
            ShowOverlay();
            await TryAutoStartRedeemsAsync();
            Log("TwitchConnectBtn_Click: DONE");
        }
        catch (Exception ex) { Log($"TwitchConnectBtn_Click EXCEPTION: {ex}"); }
    }

    private void LaunchIrc()
    {
        Log("LaunchIrc: START");
        try
        {
            _twitch?.Stop();
            if (_twitch != null)
            {
                _twitch.MessageReceived -= OnMessageReceived;
                _twitch.StatsUpdated -= (_, f) => { };
            }

            var filters = _settings.ToFilterSettings();
            var events = BuildTwitchEvents();
            var bypass = BuildTwitchBypass();

            double threshold = MpsSpinner.Value;
            _twitch = new TwitchService(_lastTwitchChannel, threshold, bypass, filters, events);
            _twitch.SuppressRedeemHeuristics = _twitchEventSub != null;

            _twitch.MessageReceived += OnMessageReceived;
            _twitch.StatsUpdated += (mps, f) => UpdateStats("twitch", mps, f);
            _twitch.StatusChanged += s => Dispatcher.BeginInvoke(() => TwitchStatusLabel.Text = s.ToUpper());
            _twitch.Disconnected += () => Dispatcher.BeginInvoke(OnIrcDisconnected);
            _twitch.ModDelete += user => Dispatcher.BeginInvoke(() => _overlay.RemoveMessageByUser(user));
            _twitch.RedeemReceived += (u, r, c) => Dispatcher.BeginInvoke(() => _overlay.AddRedeem(u, r, c));
            _twitch.EmoteProgress += (cur, total) => Dispatcher.BeginInvoke(() => OnEmoteProgress(cur, total));

            _twitch.Start();
            TwitchDisconnectBtn.IsEnabled = true;
            Log("LaunchIrc: DONE");
        }
        catch (Exception ex) { Log($"LaunchIrc EXCEPTION: {ex}"); throw; }
    }

    private async void TwitchDisconnectBtn_Click(object sender, RoutedEventArgs e)
    {
        await StopRedeemsAsync();
        _twitch?.Stop();
        _twitch?.Dispose();
        _twitch = null;
        TwitchDisconnectBtn.IsEnabled = false;
        TwitchStatusLabel.Text = "OFFLINE";
        TwitchStatusLabel.Foreground = FindResource("TextSecondary") as Brush ?? Brushes.Gray;
        TwitchEmoteProgressBorder.Visibility = Visibility.Collapsed;
        _twitchReconnectAttempt = 0;
        _twitchReconnectTimer.Stop();
    }

    private void OnIrcDisconnected()
    {
        int delay = ReconnectDelays[Math.Min(_twitchReconnectAttempt, ReconnectDelays.Length - 1)];
        _twitchReconnectAttempt++;
        TwitchStatusLabel.Text = $"RECONNECTING IN {delay}s...";
        _twitchReconnectTimer.Interval = TimeSpan.FromSeconds(delay);
        _twitchReconnectTimer.Start();
    }

    private void DoIrcReconnect()
    {
        if (!string.IsNullOrEmpty(_lastTwitchChannel)) LaunchIrc();
    }

    // ═══════════════ TWITCH REDEEMS ═══════════════

    private async Task InitializeTwitchRedeemsAsync()
    {
        try
        {
            _twitchToken = await _twitchAuth.EnsureValidTokenAsync();
            if (_twitchToken == null)
            {
                _twitchAuth.ClearToken();
                SetRedeemStatus("NOT LINKED");
                SetRedeemButton("AUTHORIZE REDEEMS");
                TwitchReauthBtn.Visibility = Visibility.Collapsed;
                return;
            }

            _twitchUser = await _twitchAuth.GetCurrentUserAsync(_twitchToken);
            SetRedeemStatus($"LINKED AS {_twitchUser.DisplayName.ToUpperInvariant()}");
            SetRedeemButton("ENABLE REDEEMS");
            TwitchReauthBtn.Visibility = Visibility.Visible;
        }
        catch (TwitchAuthException)
        {
            _twitchAuth.ClearToken();
            _twitchToken = null;
            _twitchUser = null;
            SetRedeemStatus("NOT LINKED");
            SetRedeemButton("AUTHORIZE REDEEMS");
            TwitchReauthBtn.Visibility = Visibility.Collapsed;
        }
        catch
        {
            // A network or refresh failure is not proof that the saved token is invalid.
            SetRedeemStatus("TOKEN CHECK FAILED");
            SetRedeemButton(_twitchToken != null ? "RETRY REDEEMS" : "AUTHORIZE REDEEMS");
            TwitchReauthBtn.Visibility = _twitchToken != null ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private async Task TryAutoStartRedeemsAsync()
    {
        if (_twitchRedeemsInitTask != null) await _twitchRedeemsInitTask;
        if (_twitchEventSub != null) return;
        if (_twitchToken == null)
            _twitchToken = await _twitchAuth.LoadTokenAsync();
        if (_twitchToken != null)
            await StartRedeemsAsync();
    }

    private async void TwitchRedeemsBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_twitchAuthBusy) return;
        if (_twitchEventSub != null)
        {
            bool wasLinked = _twitchToken != null;
            await StopRedeemsAsync();
            if (!wasLinked) await AuthorizeRedeemsAsync();
            return;
        }

        if (_twitchToken == null)
            await AuthorizeRedeemsAsync();
        else
            await StartRedeemsAsync();
    }

    private async void TwitchReauthBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_twitchAuthBusy) return;
        _twitchAuthCts?.Cancel();
        if (_twitchEventSub != null) await StopRedeemsAsync();

        _twitchAuth.ClearToken();
        _twitchToken = null;
        _twitchUser = null;
        SetRedeemStatus("NOT LINKED");
        SetRedeemButton("AUTHORIZE REDEEMS");
        TwitchReauthBtn.Visibility = Visibility.Collapsed;
        await AuthorizeRedeemsAsync();
    }

    private async Task AuthorizeRedeemsAsync()
    {
        if (_twitchAuthBusy) return;
        _twitchAuthBusy = true;
        _twitchAuthCts = new CancellationTokenSource();
        var ct = _twitchAuthCts.Token;
        TwitchRedeemsBtn.IsEnabled = false;
        try
        {
            SetRedeemStatus("REQUESTING CODE...");
            var device = await _twitchAuth.StartDeviceCodeAsync(ct);

            try { Clipboard.SetText(device.UserCode); } catch { }
            try { Process.Start(new ProcessStartInfo(device.VerificationUri) { UseShellExecute = true }); } catch { }

            MessageBox.Show(
                $"A browser window should have opened.\n\nGo to: {device.VerificationUri}\n\nEnter this code: {device.UserCode}\n\nSign in with the broadcaster account, approve access, then click OK.",
                "Authorize Twitch Redeems", MessageBoxButton.OK, MessageBoxImage.Information);

            SetRedeemStatus("WAITING FOR AUTHORIZATION...");
            _twitchToken = await _twitchAuth.PollForTokenAsync(device, ct);
            _twitchUser = await _twitchAuth.GetCurrentUserAsync(_twitchToken, ct);

            if (!ValidateRedeemChannel(_twitchUser)) return;

            SetRedeemStatus($"LINKED AS {_twitchUser.DisplayName.ToUpperInvariant()}");
            TwitchReauthBtn.Visibility = Visibility.Visible;
            await StartRedeemsAsync();
        }
        catch (OperationCanceledException)
        {
            SetRedeemStatus("CANCELLED");
            SetRedeemButton(_twitchToken != null ? "ENABLE REDEEMS" : "AUTHORIZE REDEEMS");
        }
        catch (Exception ex)
        {
            SetRedeemStatus("NOT LINKED");
            SetRedeemButton("AUTHORIZE REDEEMS");
            MessageBox.Show($"Twitch authorization failed:\n\n{ex.Message}", "Twitch Redeems",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _twitchAuthBusy = false;
            TwitchRedeemsBtn.IsEnabled = true;
            _twitchAuthCts?.Dispose();
            _twitchAuthCts = null;
        }
    }

    private async Task StartRedeemsAsync()
    {
        if (_twitchEventSub != null || _twitchRedeemsStarting) return;
        _twitchRedeemsStarting = true;
        try
        {
            var token = _twitchToken ?? await _twitchAuth.EnsureValidTokenAsync();
            if (token == null)
            {
                _twitchAuth.ClearToken();
                _twitchToken = null;
                _twitchUser = null;
                SetRedeemStatus("NOT LINKED");
                SetRedeemButton("AUTHORIZE REDEEMS");
                TwitchReauthBtn.Visibility = Visibility.Collapsed;
                return;
            }
            if (token.IsExpiring)
                token = await _twitchAuth.EnsureValidTokenAsync();
            if (token == null)
            {
                _twitchAuth.ClearToken();
                _twitchToken = null;
                _twitchUser = null;
                SetRedeemStatus("AUTHORIZATION EXPIRED");
                SetRedeemButton("AUTHORIZE REDEEMS");
                TwitchReauthBtn.Visibility = Visibility.Collapsed;
                return;
            }
            _twitchToken = token;

            var user = _twitchUser ?? await _twitchAuth.GetCurrentUserAsync(token);
            _twitchUser = user;
            if (!ValidateRedeemChannel(user)) return;

            var eventSub = new TwitchEventSubService(TwitchConfig.ClientId, user.Id, GetFreshAccessTokenAsync);
            _twitchEventSub = eventSub;
            if (_twitch != null) _twitch.SuppressRedeemHeuristics = true;
            eventSub.RedeemReceived += (redeemer, reward, cost) =>
                Dispatcher.BeginInvoke(() => _overlay.AddRedeem(redeemer, reward, cost));
            eventSub.StatusChanged += status =>
                Dispatcher.BeginInvoke(() =>
                {
                    if (!ReferenceEquals(_twitchEventSub, eventSub)) return;
                    SetRedeemStatus(status);

                    if (status == "CONNECTED" || status.StartsWith("CONNECTED (", StringComparison.Ordinal))
                    {
                        if (_twitch != null) _twitch.SuppressRedeemHeuristics = true;
                    }
                    else if (status == "CUSTOM REWARD SUBSCRIPTION FAILED")
                    {
                        // Fall back to IRC heuristics while EventSub retries the subscription.
                        if (_twitch != null) _twitch.SuppressRedeemHeuristics = false;
                    }
                    else if (status == "REAUTHORIZE")
                    {
                        if (_twitch != null) _twitch.SuppressRedeemHeuristics = false;
                        _twitchAuth.ClearToken();
                        _twitchToken = null;
                        _twitchUser = null;
                        TwitchReauthBtn.Visibility = Visibility.Collapsed;
                        SetRedeemButton("AUTHORIZE REDEEMS");
                    }
                });

            SetRedeemStatus("CONNECTING...");
            SetRedeemButton("DISABLE REDEEMS");
            eventSub.Start();
        }
        catch (TwitchAuthException ex)
        {
            TwitchLog.Write($"Redeem authorization error: {ex.Message}");
            _twitchEventSub?.Dispose();
            _twitchEventSub = null;
            if (_twitch != null) _twitch.SuppressRedeemHeuristics = false;
            _twitchAuth.ClearToken();
            _twitchToken = null;
            _twitchUser = null;
            SetRedeemStatus("REAUTHORIZE");
            SetRedeemButton("AUTHORIZE REDEEMS");
            TwitchReauthBtn.Visibility = Visibility.Collapsed;
            MessageBox.Show($"Twitch redeems need authorization again:\n\n{ex.Message}", "Twitch Redeems",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            TwitchLog.Write($"Redeem start error: {ex.Message}");
            _twitchEventSub?.Dispose();
            _twitchEventSub = null;
            if (_twitch != null) _twitch.SuppressRedeemHeuristics = false;
            SetRedeemStatus("ERROR");
            SetRedeemButton(_twitchToken != null ? "ENABLE REDEEMS" : "AUTHORIZE REDEEMS");
            TwitchReauthBtn.Visibility = _twitchToken != null ? Visibility.Visible : Visibility.Collapsed;
            MessageBox.Show($"Could not start Twitch redeems:\n\n{ex.Message}", "Twitch Redeems",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _twitchRedeemsStarting = false;
        }
    }

    private async Task StopRedeemsAsync()
    {
        _twitchAuthCts?.Cancel();
        var service = _twitchEventSub;
        _twitchEventSub = null;
        if (service != null)
        {
            await service.StopAsync();
            service.Dispose();
        }
        if (_twitch != null) _twitch.SuppressRedeemHeuristics = false;

        SetRedeemStatus(_twitchToken != null
            ? $"LINKED AS {_twitchUser?.DisplayName.ToUpperInvariant() ?? "TWITCH"} (DISABLED)"
            : "NOT LINKED");
        SetRedeemButton(_twitchToken != null ? "ENABLE REDEEMS" : "AUTHORIZE REDEEMS");
        TwitchReauthBtn.Visibility = _twitchToken != null ? Visibility.Visible : Visibility.Collapsed;
    }

    private bool ValidateRedeemChannel(TwitchUser user)
    {
        if (IsRedeemChannel(user.Login)) return true;

        _twitchAuth.ClearToken();
        _twitchToken = null;
        _twitchUser = null;
        SetRedeemStatus("WRONG CHANNEL");
        SetRedeemButton("AUTHORIZE REDEEMS");
        TwitchReauthBtn.Visibility = Visibility.Collapsed;
        MessageBox.Show(
            "The authorized Twitch account does not match the channel in ChatGate. Change the Twitch channel and connect first, then authorize again.",
            "Twitch Redeems", MessageBoxButton.OK, MessageBoxImage.Warning);
        return false;
    }

    private async Task<string?> GetFreshAccessTokenAsync(CancellationToken ct)
    {
        var token = await _twitchAuth.EnsureValidTokenAsync(ct);
        if (token == null) return null;
        _twitchToken = token;
        return token.AccessToken;
    }

    private bool IsRedeemChannel(string login)
    {
        string channel = (_lastTwitchChannel.Length > 0 ? _lastTwitchChannel : TwitchChannelInput.Text)
            .Trim().TrimStart('#');
        return channel.Length > 0 && string.Equals(login, channel, StringComparison.OrdinalIgnoreCase);
    }

    private void SetRedeemStatus(string text) => TwitchRedeemsStatusLabel.Text = $"REDEEMS: {text}";
    private void SetRedeemButton(string text) => TwitchRedeemsBtn.Content = text;

    private void OnEmoteProgress(int current, int total)
    {
        if (total > 0)
        {
            TwitchEmoteProgressBorder.Visibility = Visibility.Visible;
            double pct = (double)current / total * 100;
            TwitchEmoteProgressChunk.Width = TwitchEmoteProgressBorder.ActualWidth * pct / 100;
            TwitchEmoteProgressText.Text = $"{current}/{total}";

            if (current == 1 && _twitch != null)
                TwitchStatusLabel.Text = "LOADING EMOTES...";
            else if (current >= total)
            {
                if (_twitch != null) TwitchStatusLabel.Text = "CONNECTED";
                TwitchEmoteProgressBorder.Visibility = Visibility.Collapsed;
            }
            else
            {
                if (_twitch != null)
                    TwitchStatusLabel.Text = $"LOADING EMOTES ({current}/{total})...";
            }
        }
    }

    // ═══════════════ YOUTUBE ═══════════════

    private void YoutubeConnectBtn_Click(object sender, RoutedEventArgs e)
    {
        SaveSettings();
        _ytReconnectAttempt = 0;
        _lastYtHandle = YoutubeHandleInput.Text.Trim();
        _ytReconnectTimer.Stop();
        LaunchYt();
        ShowOverlay();
    }

    private void LaunchYt()
    {
        _python.StopYouTube();
        double threshold = MpsSpinner.Value;
        string bypass = GetBypassText(YoutubeBypassMember);
        var filters = _settings.ToFilterSettings();
        _python.StartYouTube(_lastYtHandle, threshold, bypass, filters);
        YoutubeDisconnectBtn.IsEnabled = true;
    }

    private void YoutubeDisconnectBtn_Click(object sender, RoutedEventArgs e)
    {
        _python.StopYouTube();
        YoutubeDisconnectBtn.IsEnabled = false;
        YoutubeStatusLabel.Text = "OFFLINE";
        YoutubeStatusLabel.Foreground = FindResource("TextSecondary") as Brush ?? Brushes.Gray;
        _ytReconnectAttempt = 0;
        _ytReconnectTimer.Stop();
    }

    private void OnYtDisconnected()
    {
        int delay = ReconnectDelays[Math.Min(_ytReconnectAttempt, ReconnectDelays.Length - 1)];
        _ytReconnectAttempt++;
        YoutubeStatusLabel.Text = $"RECONNECTING IN {delay}s...";
        _ytReconnectTimer.Interval = TimeSpan.FromSeconds(delay);
        _ytReconnectTimer.Start();
    }

    private void DoYtReconnect()
    {
        if (!string.IsNullOrEmpty(_lastYtHandle)) LaunchYt();
    }

    // ═══════════════ KICK ═══════════════

    private void KickConnectBtn_Click(object sender, RoutedEventArgs e)
    {
        SaveSettings();
        _kickReconnectAttempt = 0;
        _lastKickChannel = KickChannelInput.Text.Trim();
        _kickReconnectTimer.Stop();
        LaunchKick();
        ShowOverlay();
    }

    private void LaunchKick()
    {
        _kick?.Stop();
        if (_kick != null)
        {
            _kick.MessageReceived -= OnMessageReceived;
            _kick.StatsUpdated -= (_, f) => { };
        }

        double threshold = MpsSpinner.Value;
        string bypass = GetBypassText(KickBypassVerified);
        var filters = _settings.ToFilterSettings();

        _kick = new KickService(_lastKickChannel, threshold, bypass, filters);
        _kick.MessageReceived += OnMessageReceived;
        _kick.StatsUpdated += (mps, f) => UpdateStats("kick", mps, f);
        _kick.StatusChanged += s => Dispatcher.BeginInvoke(() => KickStatusLabel.Text = s.ToUpper());
        _kick.Disconnected += () => Dispatcher.BeginInvoke(OnKickDisconnected);

        _kick.Start();
        KickDisconnectBtn.IsEnabled = true;
    }

    private void KickDisconnectBtn_Click(object sender, RoutedEventArgs e)
    {
        _kick?.Stop();
        _kick?.Dispose();
        _kick = null;
        KickDisconnectBtn.IsEnabled = false;
        KickStatusLabel.Text = "OFFLINE";
        KickStatusLabel.Foreground = FindResource("TextSecondary") as Brush ?? Brushes.Gray;
        _kickReconnectAttempt = 0;
        _kickReconnectTimer.Stop();
    }

    private void OnKickDisconnected()
    {
        int delay = ReconnectDelays[Math.Min(_kickReconnectAttempt, ReconnectDelays.Length - 1)];
        _kickReconnectAttempt++;
        KickStatusLabel.Text = $"RECONNECTING IN {delay}s...";
        _kickReconnectTimer.Interval = TimeSpan.FromSeconds(delay);
        _kickReconnectTimer.Start();
    }

    private void DoKickReconnect()
    {
        if (!string.IsNullOrEmpty(_lastKickChannel)) LaunchKick();
    }

    // ═══════════════ TIKTOK ═══════════════

    private void TiktokConnectBtn_Click(object sender, RoutedEventArgs e)
    {
        SaveSettings();
        _tiktokReconnectAttempt = 0;
        _lastTiktokHandle = TiktokHandleInput.Text.Trim();
        _tiktokReconnectTimer.Stop();
        LaunchTiktok();
        ShowOverlay();
    }

    private void LaunchTiktok()
    {
        _python.StopTikTok();
        double threshold = MpsSpinner.Value;
        string bypass = GetBypassText(TiktokBypassFollower);
        var filters = _settings.ToFilterSettings();
        _python.StartTikTok(_lastTiktokHandle, threshold, bypass, filters);
        TiktokDisconnectBtn.IsEnabled = true;
    }

    private void TiktokDisconnectBtn_Click(object sender, RoutedEventArgs e)
    {
        _python.StopTikTok();
        TiktokDisconnectBtn.IsEnabled = false;
        TiktokStatusLabel.Text = "OFFLINE";
        TiktokStatusLabel.Foreground = FindResource("TextSecondary") as Brush ?? Brushes.Gray;
        _tiktokReconnectAttempt = 0;
        _tiktokReconnectTimer.Stop();
    }

    private void OnTiktokDisconnected()
    {
        int delay = ReconnectDelays[Math.Min(_tiktokReconnectAttempt, ReconnectDelays.Length - 1)];
        _tiktokReconnectAttempt++;
        TiktokStatusLabel.Text = $"RECONNECTING IN {delay}s...";
        _tiktokReconnectTimer.Interval = TimeSpan.FromSeconds(delay);
        _tiktokReconnectTimer.Start();
    }

    private void DoTiktokReconnect()
    {
        if (!string.IsNullOrEmpty(_lastTiktokHandle)) LaunchTiktok();
    }

    // ═══════════════ OVERLAY ═══════════════

    private void ShowOverlay()
    {
        Log("ShowOverlay: START");
        try
        {
            if (!_overlayActive)
            {
                _overlayActive = true;
                _overlay.Window.Show();
                _overlay.SetClickThrough(true);
            }
            Log("ShowOverlay: DONE");
        }
        catch (Exception ex) { Log($"ShowOverlay EXCEPTION: {ex}"); throw; }
    }

    private void ToggleOverlay()
    {
        _overlayActive = !_overlayActive;
        if (_overlayActive) { _overlay.Window.Show(); _overlay.SetClickThrough(true); }
        else _overlay.Window.Hide();
    }

    private void MoveButton_Checked(object sender, RoutedEventArgs e)
    {
        MoveButton.Content = "LOCK POSITION";
        _overlay.SetClickThrough(false);
        _overlay.Window.Show();
    }

    private void MoveButton_Unchecked(object sender, RoutedEventArgs e)
    {
        MoveButton.Content = "UNLOCK OVERLAY TO MOVE";
        _overlay.SetClickThrough(true);
        SaveSettings();
    }

    // ═══════════════ STATS ═══════════════

    private void UpdateStats(string platform, double mps, bool filtering)
    {
        _pendingMps[platform] = mps;
        _pendingFiltering[platform] = filtering;
    }

    private void FlushMpsUi()
    {
        try
        {
            double threshold = MpsSpinner.Value;
            bool combined = CombinedMpsCheck.IsChecked == true;

            if (combined)
            {
                double maxMps = _pendingMps.Values.DefaultIfEmpty(0).Max();
                bool filtering = maxMps >= threshold;
                string gateColor = filtering ? "#ff4444" : "#44cc44";
                string gateText = filtering ? "GATE CLOSED" : "GATE OPEN";
                string statusText = $"CONNECTED  |  {gateText}  |  MPS: {maxMps:F1}";

                MpsLabel.Text = $"MPS: {maxMps:F1}";
                MpsLabel.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(gateColor));

                if (_twitch != null && _twitch.IsRunning)
                {
                    TwitchStatusLabel.Text = statusText;
                    TwitchStatusLabel.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(gateColor));
                }
                if (_python != null && YoutubeStatusLabel.Text.Contains("CONNECTED"))
                {
                    YoutubeStatusLabel.Text = statusText;
                    YoutubeStatusLabel.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(gateColor));
                }
            }
            else
            {
                UpdatePlatformStatus("twitch", TwitchStatusLabel, _twitch != null && _twitch.IsRunning, threshold);
                UpdatePlatformStatus("youtube", YoutubeStatusLabel,
                    YoutubeStatusLabel.Text.Contains("CONNECTED"), threshold);
                UpdatePlatformStatus("kick", KickStatusLabel, _kick != null && _kick.IsRunning, threshold);

                double displayMps = 0;
                if (_twitch != null && _twitch.IsRunning) displayMps = Math.Max(displayMps, _pendingMps["twitch"]);
                if (YoutubeStatusLabel.Text.Contains("CONNECTED")) displayMps = Math.Max(displayMps, _pendingMps["youtube"]);
                if (_kick != null && _kick.IsRunning) displayMps = Math.Max(displayMps, _pendingMps["kick"]);
                MpsLabel.Text = $"MPS: {displayMps:F1}";
                MpsLabel.Foreground = FindResource("TextSecondary") as Brush ?? Brushes.Gray;
            }
        } catch { }
    }

    private void UpdatePlatformStatus(string platform, TextBlock label, bool isActive, double threshold)
    {
        if (!isActive) return;
        double mps = _pendingMps.GetValueOrDefault(platform, 0);
        bool filtering = mps >= threshold;
        string color = filtering ? "#ff4444" : "#44cc44";
        string gateText = filtering ? "GATE CLOSED" : "GATE OPEN";
        label.Text = $"CONNECTED  |  {gateText}  |  MPS: {mps:F1}";
        label.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
    }

    // ═══════════════ THEME ═══════════════

    private void ThemeToggle_Click(object sender, RoutedEventArgs e)
    {
        _isDarkMode = !_isDarkMode;
        ApplyTheme();
        SaveSettings();
    }

    private void ApplyTheme()
    {
        var resources = Resources;
        if (_isDarkMode)
        {
            ThemeToggleButton.Content = "\u263E";
            ThemeToggleButton.ToolTip = "Switch to Light Mode";
            resources["WindowBg"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#18181b"));
            resources["WidgetBg"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#26262c"));
            resources["WidgetBgHover"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2f2f36"));
            resources["WidgetBorder"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#464649"));
            resources["WidgetBorderFocus"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#9146FF"));
            resources["TextPrimary"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#efeff1"));
            resources["TextSecondary"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#888888"));
            resources["TextMuted"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#666666"));
            resources["SeparatorColor"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#464649"));
            resources["TabBg"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#26262c"));
            resources["TabHeaderBg"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1e1e22"));
            resources["ProgressTrack"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#333333"));
            resources["WarningYellow"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#888888"));
        }
        else
        {
            ThemeToggleButton.Content = "\u2600";
            ThemeToggleButton.ToolTip = "Switch to Dark Mode";
            resources["WindowBg"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#f0f0f0"));
            resources["WidgetBg"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#ffffff"));
            resources["WidgetBgHover"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#e8e8e8"));
            resources["WidgetBorder"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#cccccc"));
            resources["WidgetBorderFocus"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#9146FF"));
            resources["TextPrimary"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1a1a1a"));
            resources["TextSecondary"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#555555"));
            resources["TextMuted"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#888888"));
            resources["SeparatorColor"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#cccccc"));
            resources["TabBg"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#ffffff"));
            resources["TabHeaderBg"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#e0e0e0"));
            resources["ProgressTrack"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#dddddd"));
            resources["WarningYellow"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#555555"));
        }
    }

    // ═══════════════ HOTKEY ═══════════════

    protected override void OnClosed(EventArgs e)
    {
        try { HotkeyService.Unregister(this); } catch { }
        base.OnClosed(e);
    }

    // ═══════════════ TTS ═══════════════

    private void TtsReadMessages_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingSettings) return;
        _tts.Enabled = TtsReadMessages.IsChecked == true;
        SaveSettings();
    }

    private void TtsMinWords_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loadingSettings) return;
        _tts.MinWords = (int)TtsMinWords.Value;
        SaveSettings();
    }

    // ═══════════════ BUBBLE LISTS ═══════════════

    private void AlwaysBlockInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !string.IsNullOrWhiteSpace(AlwaysBlockInput.Text))
        {
            AddBubbleItem(AlwaysBlockItems, _alwaysBlockWords, AlwaysBlockInput.Text.Trim(), SaveSettings);
            AlwaysBlockInput.Text = "";
            e.Handled = true;
        }
    }

    private void VolumeBlockInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !string.IsNullOrWhiteSpace(VolumeBlockInput.Text))
        {
            AddBubbleItem(VolumeBlockItems, _volumeBlockWords, VolumeBlockInput.Text.Trim(), SaveSettings);
            VolumeBlockInput.Text = "";
            e.Handled = true;
        }
    }

    private void UserWhitelistInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !string.IsNullOrWhiteSpace(UserWhitelistInput.Text))
        {
            AddBubbleItem(UserWhitelistItems, _userWhitelist, UserWhitelistInput.Text.Trim(), SaveSettings);
            UserWhitelistInput.Text = "";
            e.Handled = true;
        }
    }

    private void UserBlacklistInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !string.IsNullOrWhiteSpace(UserBlacklistInput.Text))
        {
            AddBubbleItem(UserBlacklistItems, _userBlacklist, UserBlacklistInput.Text.Trim(), SaveSettings);
            UserBlacklistInput.Text = "";
            e.Handled = true;
        }
    }

    private void TtsNicknameInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !string.IsNullOrWhiteSpace(TtsNicknameInput.Text))
        {
            string text = TtsNicknameInput.Text.Trim();
            if (!text.Contains(':'))
            {
                MessageBox.Show("Nicknames must use the format username:nickname", "Invalid entry");
                return;
            }
            AddBubbleItem(TtsNicknameItems, _ttsNicknames, text,
                () => { _tts.Nicknames = ParseNicknames(_ttsNicknames); SaveSettings(); });
            TtsNicknameInput.Text = "";
            e.Handled = true;
        }
    }

    private void TtsBlacklistInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !string.IsNullOrWhiteSpace(TtsBlacklistInput.Text))
        {
            AddBubbleItem(TtsBlacklistItems, _ttsBlacklist, TtsBlacklistInput.Text.Trim(),
                () => { _tts.Blacklist = new HashSet<string>(_ttsBlacklist, StringComparer.OrdinalIgnoreCase); SaveSettings(); });
            TtsBlacklistInput.Text = "";
            e.Handled = true;
        }
    }

    private static void AddBubbleItem(ItemsControl itemsControl, List<string> list, string text, Action? onChanged = null)
    {
        if (list.Contains(text)) return;
        list.Add(text);

        var border = new Border
        {
            Style = (Style)itemsControl.FindResource("BubbleTag"),
            Margin = new Thickness(3),
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children =
                {
                    new TextBlock
                    {
                        Text = text,
                        Foreground = Brushes.White,
                        FontSize = 12,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(0, 0, 4, 0),
                    },
                    CreateRemoveButton(itemsControl, list, text, onChanged)
                }
            }
        };
        itemsControl.Items.Add(border);
    }

    private static Button CreateRemoveButton(ItemsControl itemsControl, List<string> list, string text, Action? onChanged)
    {
        var btn = new Button
        {
            Content = "\u2715",
            FontSize = 10,
            FontWeight = FontWeights.Bold,
            Foreground = Brushes.Gray,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            Padding = new Thickness(4, 0, 4, 0),
        };
        btn.Click += (_, _) =>
        {
            list.Remove(text);
            for (int i = 0; i < itemsControl.Items.Count; i++)
            {
                if (itemsControl.Items[i] is Border b && b.Child is StackPanel sp &&
                    sp.Children.OfType<TextBlock>().FirstOrDefault()?.Text == text)
                {
                    itemsControl.Items.RemoveAt(i);
                    break;
                }
            }
            // A removal is a settings change: persist it and push it to the live connections.
            onChanged?.Invoke();
        };
        return btn;
    }

    private static Dictionary<string, string> ParseNicknames(List<string> entries)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            var parts = entry.Split(':', 2);
            if (parts.Length == 2 && !string.IsNullOrWhiteSpace(parts[0]))
                map[parts[0].Trim()] = parts[1].Trim();
        }
        return map;
    }

    // ═══════════════ UPDATE CHECK ═══════════════

    private async Task CheckUpdateAsync()
    {
        await Task.Delay(1000);
        try
        {
            var (tag, url) = await UpdateService.CheckForUpdateAsync(CurrentVersion);
            Dispatcher.BeginInvoke(() =>
            {
                if (tag != null)
                {
                    _latestTag = tag;
                    _latestUrl = url;
                    VersionLabel.Text = $"\u2B06 UPDATE AVAILABLE: {tag}  (click to install)";
                    VersionLabel.Foreground = new SolidColorBrush(Colors.SpringGreen);
                }
                else
                {
                    VersionLabel.Text = $"v{CurrentVersion} (Latest)";
                }
            });
        } catch { }
    }

    private void VersionLabel_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_latestTag == null || _latestUrl == null) return;
        var result = MessageBox.Show(
            $"A new version ({_latestTag}) is available.\n\nDownload and install now?\nChatGate will close when the installer launches.",
            "Update ChatGate", MessageBoxButton.YesNo, MessageBoxImage.Information);
        if (result == MessageBoxResult.Yes)
        {
            _ = UpdateService.DownloadAndInstall(_latestUrl, _latestTag);
        }
    }

    // ═══════════════ HELPERS ═══════════════

    private void StopAllThreads()
    {
        _twitchAuthCts?.Cancel();
        _twitch?.Stop();
        _twitchEventSub?.Dispose();
        _twitchEventSub = null;
        _kick?.Stop();
        _python.StopAll();
        _tts.Stop();
    }
}
