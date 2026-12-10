using System.Globalization;
using System.Net;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using ChatGate.Models;

namespace ChatGate.Services;

public class OverlayHost : IDisposable
{
    private static void Log(string msg) => TwitchLog.Write("Overlay", msg);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_LAYERED = 0x00080000;
    private const int WS_EX_TRANSPARENT = 0x00000020;

    private readonly Window _window;
    private readonly WebView2CompositionControl _webView;
    private readonly Border _dragHandle;

    private int _nextMsgId;
    // Stored one entry per message, not one string: a deleted message must not come
    // back when the page is rebuilt from the stored HTML.
    private readonly List<string> _entries = [];
    private int _fontSize = 14;
    private double _opacity = 0.5;
    private bool _clickThrough;
    private bool _disposed;

    private Point? _dragStart;
    private bool _isDragging;

    private static readonly Dictionary<string, string> BadgeCache = new(StringComparer.OrdinalIgnoreCase);
    private static bool _badgesLoaded;

    public Window Window => _window;

    public OverlayHost()
    {
        _webView = new WebView2CompositionControl
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch
        };

        _dragHandle = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(200, 145, 70, 255)),
            Child = new TextBlock
            {
                Text = "DRAG TO MOVE",
                Foreground = Brushes.White,
                FontWeight = FontWeights.Bold,
                FontSize = 12,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Padding = new Thickness(8, 4, 8, 4)
            },
            Height = 28,
            Cursor = Cursors.SizeAll,
            Visibility = Visibility.Visible
        };

        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(_dragHandle, 0);
        Grid.SetRow(_webView, 1);
        grid.Children.Add(_dragHandle);
        grid.Children.Add(_webView);

        _window = new Window
        {
            Topmost = true,
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            ShowInTaskbar = false,
            Content = grid,
            Left = 100,
            Top = 100,
            Width = 400,
            Height = 600,
            ResizeMode = ResizeMode.NoResize
        };

        _dragHandle.MouseLeftButtonDown += OnDragHandleMouseDown;
        _window.MouseLeftButtonUp += OnWindowMouseLeftButtonUp;
        _window.MouseMove += OnWindowMouseMove;

        _window.Loaded += OnWindowLoaded;
    }

    private void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        Log("OnWindowLoaded: START");
        try
        {
            LoadBadges();
            Log("OnWindowLoaded: Badges loaded");
            _ = InitWebViewAsync();
            Log("OnWindowLoaded: WebView init started");
        }
        catch (Exception ex) { Log($"OnWindowLoaded EXCEPTION: {ex}"); }
    }

    private async Task InitWebViewAsync()
    {
        try
        {
            await _webView.EnsureCoreWebView2Async(null);

            var core = _webView.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.IsWebMessageEnabled = false;
            core.Settings.AreDefaultScriptDialogsEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.Settings.IsBuiltInErrorPageEnabled = false;

            core.NewWindowRequested += (_, args) => args.Handled = true;
            core.NavigationStarting += (_, args) =>
            {
                if (!IsInternalNavigation(args.Uri)) args.Cancel = true;
            };
            core.PermissionRequested += (_, args) =>
                args.State = CoreWebView2PermissionState.Deny;

            // A rebuild (the fallback below) only paints once the new document is
            // loaded, which can be later than AddMessage's scroll timers.
            core.NavigationCompleted += (_, _) => ScheduleScroll();

            MakeWebViewTransparent();
            _setHtml();
        }
        catch (Exception ex)
        {
            Log($"InitWebViewAsync EXCEPTION: {ex}");
        }
    }

    private void MakeWebViewTransparent()
    {
        try
        {
            // The composition control renders through DirectComposition, so a transparent
            // WPF background plus a transparent WebView background lets the game show through.
            _webView.DefaultBackgroundColor = System.Drawing.Color.Transparent;
        }
        catch (Exception ex) { Log($"MakeWebViewTransparent EXCEPTION: {ex}"); }
    }

    private static bool IsInternalNavigation(string? uri)
    {
        if (string.IsNullOrEmpty(uri)) return false;
        return uri.StartsWith("about:blank", StringComparison.OrdinalIgnoreCase) ||
               uri.StartsWith("data:text/html", StringComparison.OrdinalIgnoreCase);
    }

    private static void LoadBadges()
    {
        if (_badgesLoaded) return;
        _badgesLoaded = true;

        string baseDir = AppDomain.CurrentDomain.BaseDirectory;
        string badgeDir = Path.Combine(baseDir, "Resources", "badges");
        if (!Directory.Exists(badgeDir)) return;

        foreach (char token in new[] { 'm', 'v', 's', 'k', 't' })
        {
            string? path = BadgeAssets.FindFile(badgeDir, token);
            if (path == null) continue;
            try
            {
                byte[] bytes = File.ReadAllBytes(path);
                string b64 = Convert.ToBase64String(bytes);
                BadgeCache[token.ToString()] = b64;
                Log($"Badge {token} loaded from {Path.GetFileName(path)}");
            }
            catch
            {
            }
        }
    }

    private static string GetBadgeHtml(char token, int size)
    {
        string key = char.ToLower(token).ToString();
        if (BadgeCache.TryGetValue(key, out string? b64))
        {
            return $"<img src='data:image/png;base64,{b64}' width='{size}' height='{size}' style='vertical-align:middle;'> ";
        }
        return GetBadgeFallback(token);
    }

    private static string GetBadgeFallback(char token) => char.ToLower(token) switch
    {
        'm' => "<span style='color:#9146FF;'>🛡️</span> ",
        'v' => "<span style='color:#ffcc00;'>💎</span> ",
        's' => "<span style='color:#FFD700;'>★</span> ",
        'k' => "<span style='color:#00D084;'>[K]</span> ",
        't' => "<span style='color:#000000;'>[T]</span> ",
        _ => ""
    };

    private static string ReplaceBadges(string html, int fontSize)
    {
        int size = Math.Max(12, fontSize - 2);
        var result = new System.Text.StringBuilder(html.Length);
        int i = 0;
        while (i < html.Length)
        {
            if (i + 2 < html.Length && html[i] == '[')
            {
                char c = char.ToLower(html[i + 1]);
                if ((c == 'm' || c == 'v' || c == 's' || c == 'k' || c == 't') && html[i + 2] == ']')
                {
                    result.Append(GetBadgeHtml(c, size));
                    i += 3;
                    continue;
                }
            }
            result.Append(html[i]);
            i++;
        }
        return result.ToString();
    }

    private void _setHtml()
    {
        string html = string.Concat(_entries);
        int fs = _fontSize;
        string alpha = _opacity.ToString("0.###", CultureInfo.InvariantCulture);

        string doc =
            "<!DOCTYPE html>\n<html>\n<head>\n<meta charset=\"utf-8\">\n<style>\n" +
            $"* {{ box-sizing: border-box; }} html, body {{ width:100%; height:100%; background: transparent; color: #efeff1; font-family: 'Segoe UI', sans-serif; margin: 0; overflow: hidden; }}\n" +
            $":root {{ --overlay-alpha: {alpha}; }}\n" +
            "#chat { width:100%; height:100%; display:flex; flex-direction:column; background: rgba(14,14,16,var(--overlay-alpha)); }\n" +
            $"#messages {{ flex: 1 1 auto; min-height: 0; padding: 8px 0; overflow-y: auto; -ms-overflow-style: none; scrollbar-width: none; font-size: {fs}px; font-weight: 400; opacity: var(--overlay-alpha); }}\n" +
            "#messages::-webkit-scrollbar { width: 0; height: 0; display: none; }\n" +
            ".chat-line__message { position: relative; padding: 3px 8px; line-height: 1.45; overflow-wrap: anywhere; }\n" +
            ".chat-line__message:hover { background: rgba(255,255,255,.04); } .chat-line__timestamp { color: #adadb8; font-size: .82em; margin-right: 5px; }\n" +
            ".chat-line__message b { font-weight: 700; } .chat-line__message img { max-width: 2em; max-height: 2em; vertical-align: middle; }\n" +
            "a { color: #a970ff; }\n" +
            "</style>\n</head>\n<body>\n" +
            "<div id=\"chat\"><div id=\"messages\" role=\"log\" aria-label=\"Chat messages\">" +
            html +
            "</div></div>\n</body>\n</html>";

        if (_webView.CoreWebView2 != null)
            _webView.CoreWebView2.NavigateToString(doc);
    }

    private async Task AppendHtmlAsync(string html)
    {
        if (_webView.CoreWebView2 == null) return;

        // The script reports whether the line landed in the page. A page that is
        // still loading has no #messages yet, and the insert would be lost: the
        // line would stay in _entries and never appear until the next rebuild.
        string literal = JsonSerializer.Serialize(html);
        string js = $"(function(){{var m=document.getElementById('messages');" +
                    $"if(!m)return false;m.insertAdjacentHTML('beforeend',{literal});return true;}})();";
        bool inserted = false;
        try
        {
            string result = await _webView.CoreWebView2.ExecuteScriptAsync(js);
            inserted = string.Equals(result, "true", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            inserted = false;
        }

        if (!inserted)
        {
            // Replay every stored line; this also replaces a stale frame. The delay
            // keeps a burst of messages from queueing one rebuild each.
            QueueRebuild();
            return;
        }

        NudgeRender();
    }

    private bool _rebuildQueued;

    private void QueueRebuild()
    {
        if (_rebuildQueued) return;
        _rebuildQueued = true;
        _ = RebuildLater();
    }

    private async Task RebuildLater()
    {
        await Task.Delay(150);
        _rebuildQueued = false;
        _setHtml();
    }

    // WebView2CompositionControl can hold the previous frame until WPF renders
    // again, so the last message of a quiet chat could stay invisible. Ask for a
    // render now and once more after the new frame has arrived.
    private void NudgeRender()
    {
        try
        {
            _webView.InvalidateVisual();
            _window.InvalidateVisual();
        }
        catch { }
        _ = DelayedNudge();
    }

    private async Task DelayedNudge()
    {
        await Task.Delay(80);
        try
        {
            _webView.InvalidateVisual();
            _window.InvalidateVisual();
        }
        catch { }
    }

    // Drop the oldest lines from the page with the stored list. The newest line
    // must stay: clearing the log here is what hid the last message until the
    // next one arrived.
    private void TrimOldMessages()
    {
        int drop = OverlayHistory.Trim(_entries);
        if (drop <= 0) return;

        if (_webView.CoreWebView2 == null) return; // the page is rebuilt from _entries

        string js = $"(function(){{var m=document.getElementById('messages');if(!m)return;" +
                    $"for(var i=0;i<{drop};i++){{var f=m.firstElementChild;if(!f)break;m.removeChild(f);}}}})();";
        try
        {
            _webView.CoreWebView2.ExecuteScriptAsync(js);
        }
        catch
        {
            _setHtml();
        }
    }

    private void ScrollToBottom()
    {
        if (_webView.CoreWebView2 == null) return;

        string js = "(function(){var m=document.getElementById('messages');if(m){m.scrollTop=m.scrollHeight;var l=m.lastElementChild;if(l)l.scrollIntoView();}})();";
        try
        {
            _webView.CoreWebView2.ExecuteScriptAsync(js);
        }
        catch
        {
        }
    }

    private void ScheduleScroll()
    {
        _ = DelayedScroll(50);
        _ = DelayedScroll(100);
        _ = DelayedScroll(200);
    }

    private async Task DelayedScroll(int ms)
    {
        await Task.Delay(ms);
        ScrollToBottom();
    }

    public void SetClickThrough(bool enabled)
    {
        Log($"SetClickThrough({enabled})");
        try
        {
            _clickThrough = enabled;
            IntPtr hwnd = new WindowInteropHelper(_window).Handle;
            Log($"  hwnd={hwnd}");
            int style = GetWindowLong(hwnd, GWL_EXSTYLE);

            if (enabled)
            {
                _dragHandle.Visibility = Visibility.Collapsed;
                SetWindowLong(hwnd, GWL_EXSTYLE, style | WS_EX_LAYERED | WS_EX_TRANSPARENT);
                if (_webView.CoreWebView2 != null)
                    _webView.CoreWebView2.ExecuteScriptAsync("document.body.style.pointerEvents='none';");
            }
            else
            {
                _dragHandle.Visibility = Visibility.Visible;
                SetWindowLong(hwnd, GWL_EXSTYLE, style & ~WS_EX_TRANSPARENT);
                if (_webView.CoreWebView2 != null)
                    _webView.CoreWebView2.ExecuteScriptAsync("document.body.style.pointerEvents='auto';");
            }
            Log("SetClickThrough: DONE");
        }
        catch (Exception ex) { Log($"SetClickThrough EXCEPTION: {ex}"); throw; }
    }

    public void SetStyle(int fontSize, double opacity)
    {
        _fontSize = fontSize;
        _opacity = Math.Clamp(opacity, 0.05, 1.0);

        try
        {
            if (_webView.CoreWebView2 == null) return;
            string alpha = _opacity.ToString("0.###", CultureInfo.InvariantCulture);
            string js =
                $"document.documentElement.style.setProperty('--overlay-alpha','{alpha}');" +
                $"var m=document.getElementById('messages');if(m)m.style.fontSize='{fontSize}px';";
            _webView.CoreWebView2.ExecuteScriptAsync(js);
        }
        catch { }
    }

    public void AddMessage(string html)
    {
        html = OverlaySanitizer.Sanitize(html);
        html = ReplaceBadges(html, _fontSize);
        int msgId = Interlocked.Increment(ref _nextMsgId) - 1;
        string timestamp = DateTime.Now.ToString("h:mm", CultureInfo.InvariantCulture);
        string wrapped = $"<div id=\"msg_{msgId}\" class=\"chat-line__message\"><span class=\"chat-line__timestamp\">{timestamp}</span>{html}</div>";
        _entries.Add(wrapped);
        _ = AppendHtmlAsync(wrapped);
        TrimOldMessages();
        ScheduleScroll();
    }

    public void AddRedeem(string user, string reward, string cost)
    {
        int size = Math.Max(12, _fontSize);
        string safeUser = WebUtility.HtmlEncode(user);
        string safeReward = WebUtility.HtmlEncode(reward);
        string safeCost = WebUtility.HtmlEncode(cost ?? "");
        string svg = "<svg width=\"18\" height=\"18\" viewBox=\"0 0 24 24\">"
            + "<path d=\"M12 5v2a5 5 0 0 1 5 5h2a7 7 0 0 0-7-7Z\"></path>"
            + "<path fill-rule=\"evenodd\" d=\"M1 12C1 5.925 5.925 1 12 1s11 4.925 11 11-4.925 11-11 11S1 18.075 1 12Zm11 9a9 9 0 1 1 0-18 9 9 0 0 1 0 18Z\" clip-rule=\"evenodd\"></path>"
            + "</svg>";

        string banner =
            "<div style=\"padding:5px 8px; margin:4px 0; background:linear-gradient(90deg,#fff6d6,#ffe680);border-radius:5px; border:1px solid #f0c070;\">" +
            "<div style=\"display:flex; align-items:center; gap:7px;\">" +
            $"<div style=\"width:22px;height:22px;flex:0 0 22px;\">{svg}</div>" +
            $"<div style=\"flex:1; color:#1b1b1b; font-size:{size}px; font-weight:600;\">" +
            $"{safeUser} <span style=\"font-weight:500;\">redeemed</span> <span style=\"color:#b35a00;\">{safeReward}</span>" +
            "</div>" +
            $"<div style=\"flex:0 0 auto; font-weight:700; color:#b35a00; font-size:{size}px;\">{safeCost}</div>" +
            "</div></div>";

        _entries.Add(banner);
        _ = AppendHtmlAsync(banner);
        TrimOldMessages();
        ScheduleScroll();
    }

    public void RemoveMessageByUser(string username)
    {
        if (_webView.CoreWebView2 == null) return;

        string literal = JsonSerializer.Serialize(username);
        string js =
            "(function(){var msgs=document.querySelectorAll('#messages > div');" +
            "for(var i=0;i<msgs.length;i++){" +
            $"if(msgs[i].innerText.indexOf({literal})!==-1){{msgs[i].remove();}}" +
            "}})();";
        try
        {
            _webView.CoreWebView2.ExecuteScriptAsync(js);
        }
        catch
        {
        }

        // Keep the stored HTML in step with the DOM so a rebuild cannot resurrect them.
        _entries.RemoveAll(e => WebUtility.HtmlDecode(e).Contains(username, StringComparison.Ordinal));
    }

    // A single deleted Twitch message: drop that one line, not the whole user's history.
    public void RemoveMessage(string messageId)
    {
        if (_entries.RemoveAll(e => e.Contains(messageId, StringComparison.Ordinal)) == 0) return;
        if (_webView.CoreWebView2 == null) return;

        string literal = JsonSerializer.Serialize(messageId);
        string js =
            "(function(){var n=document.querySelectorAll('[data-cg-msg]');" +
            "for(var i=0;i<n.length;i++){" +
            $"if(n[i].getAttribute('data-cg-msg')==={literal}){{" +
            "var m=n[i].closest('.chat-line__message');if(m)m.remove();" +
            "}}}return n.length;}})();";
        try
        {
            _webView.CoreWebView2.ExecuteScriptAsync(js);
        }
        catch
        {
        }
    }

    public void Clear()
    {
        _entries.Clear();
        _nextMsgId = 0;
        _setHtml();
    }

    private void OnDragHandleMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_clickThrough) return;
        _dragStart = e.GetPosition(_window);
        _isDragging = true;
        _window.CaptureMouse();
    }

    private void OnWindowMouseMove(object sender, MouseEventArgs e)
    {
        if (!_isDragging || !_dragStart.HasValue) return;
        Point pos = e.GetPosition(_window);
        _window.Left += pos.X - _dragStart.Value.X;
        _window.Top += pos.Y - _dragStart.Value.Y;
    }

    private void OnWindowMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_isDragging)
        {
            _isDragging = false;
            _dragStart = null;
            _window.ReleaseMouseCapture();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _window?.Close(); }
        catch { }
        try { _webView?.Dispose(); }
        catch { }
        GC.SuppressFinalize(this);
    }
}
