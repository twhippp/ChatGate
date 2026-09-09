using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Wpf;
using ChatGate.Models;

namespace ChatGate.Services;

public class OverlayHost : IDisposable
{
    private static void Log(string msg)
    {
        try
        {
            string path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ChatGate", "debug.log");
            File.AppendAllText(path, $"[{DateTime.Now:HH:mm:ss.fff}] [Overlay] {msg}\n");
        }
        catch { }
    }
    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint crKey, byte bAlpha, uint dwFlags);

    private const uint LWA_COLORKEY = 0x00000001;
    private const uint LWA_ALPHA = 0x00000002;

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_LAYERED = 0x00080000;
    private const int WS_EX_TRANSPARENT = 0x00000020;

    private readonly Window _window;
    private readonly WebView2 _webView;
    private readonly Border _dragHandle;

    private int _nextMsgId;
    private string _htmlContent = "";
    private int _fontSize = 14;
    private double _opacity = 0.5;
    private bool _clickThrough;
    private bool _disposed;

    private Point? _dragStart;
    private bool _isDragging;

    private static readonly Dictionary<string, string> BadgeCache = new(StringComparer.OrdinalIgnoreCase);
    private static bool _badgesLoaded;

    public Window Window => _window;
    public bool ShowLinkPreviews { get; set; } = true;

    public OverlayHost()
    {
        _webView = new WebView2();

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
            await _webView.EnsureCoreWebView2Async();
            MakeWebViewTransparent();
            _setHtml("");
        }
        catch
        {
        }
    }

    private void MakeWebViewTransparent()
    {
        try
        {
            var prop = _webView.GetType().GetProperty("CoreWebView2Controller",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
            var ctrl = prop?.GetValue(_webView);
            if (ctrl == null) return;

            var bg = ctrl.GetType().GetProperty("BackgroundColor");
            if (bg == null) return;

            if (bg.PropertyType == typeof(System.Drawing.Color))
                bg.SetValue(ctrl, System.Drawing.Color.Transparent);
            else if (bg.PropertyType == typeof(System.Windows.Media.Color))
                bg.SetValue(ctrl, System.Windows.Media.Colors.Transparent);
        }
        catch { }
    }

    private static void LoadBadges()
    {
        if (_badgesLoaded) return;
        _badgesLoaded = true;

        string baseDir = AppDomain.CurrentDomain.BaseDirectory;
        string badgeDir = Path.Combine(baseDir, "Resources", "badges");
        if (!Directory.Exists(badgeDir)) return;

        var tokenMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["m"] = "mod.png",
            ["v"] = "vip.png",
            ["s"] = "sub.png",
            ["k"] = "kick.png",
            ["t"] = "twitch.png"
        };

        foreach (var (token, file) in tokenMap)
        {
            string path = Path.Combine(badgeDir, file);
            if (!File.Exists(path)) continue;
            try
            {
                byte[] bytes = File.ReadAllBytes(path);
                string b64 = Convert.ToBase64String(bytes);
                BadgeCache[token] = b64;
            }
            catch
            {
            }
        }
    }

    private string GetBadgeHtml(char token, int size)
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
                    // We need an instance reference for GetBadgeHtml since BadgeCache is static
                    // but we already made GetBadgeHtml an instance method — use a small trick:
                    // Build inline since BadgeCache is static.
                    string key = c.ToString();
                    if (BadgeCache.TryGetValue(key, out string? b64))
                        result.Append($"<img src='data:image/png;base64,{b64}' width='{size}' height='{size}' style='vertical-align:middle;'> ");
                    else
                        result.Append(GetBadgeFallback(c));
                    i += 3;
                    continue;
                }
            }
            result.Append(html[i]);
            i++;
        }
        return result.ToString();
    }

    private void _setHtml(string html)
    {
        _htmlContent = html;
        int fs = _fontSize;

        string doc =
            "<!DOCTYPE html>\n<html>\n<head>\n<meta charset=\"utf-8\">\n<style>\n" +
            $"html, body {{ background-color: #000000; color: white; font-family: 'Segoe UI'; font-weight: bold; font-size: {fs}px; margin: 0; padding: 4px; height: 100%; overflow: hidden; }}\n" +
            "div { margin-bottom: 2px; }\n" +
            "#messages { padding-bottom: 8px; max-height: 100%; overflow-y: auto; -ms-overflow-style: none; scrollbar-width: none; }\n" +
            "#messages::-webkit-scrollbar { width: 0px; height: 0px; display: none; }\n" +
            "a { color: #4da6ff; }\n" +
            "img { vertical-align: middle; }\n" +
            "</style>\n</head>\n<body>\n" +
            $"<div id=\"messages\">{html}</div>\n</body>\n</html>";

        if (_webView.CoreWebView2 != null)
            _webView.NavigateToString(doc);
    }

    private void AppendHtml(string html)
    {
        if (_webView.CoreWebView2 == null) return;

        string escaped = html
            .Replace("\\", "\\\\")
            .Replace("'", "\\'")
            .Replace("\r", "")
            .Replace("\n", "\\n");

        string js = $"(function(){{var m=document.getElementById('messages');if(m)m.insertAdjacentHTML('beforeend','{escaped}');}})();";
        try
        {
            _webView.CoreWebView2.ExecuteScriptAsync(js);
        }
        catch
        {
            _setHtml(_htmlContent);
        }
    }

    private void ScrollToBottom()
    {
        if (_webView.CoreWebView2 == null) return;

        if (_nextMsgId > 500)
        {
            _htmlContent = "";
            _nextMsgId = 0;
            try
            {
                _webView.CoreWebView2.ExecuteScriptAsync("var m=document.getElementById('messages');if(m)m.innerHTML='';");
            }
            catch
            {
                _setHtml("");
            }
            return;
        }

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
        _opacity = opacity;

        try
        {
            IntPtr hwnd = new WindowInteropHelper(_window).Handle;
            GetWindowLong(hwnd, GWL_EXSTYLE);
            SetWindowLong(hwnd, GWL_EXSTYLE, GetWindowLong(hwnd, GWL_EXSTYLE) | WS_EX_LAYERED);
            byte alpha = (byte)Math.Round(opacity * 255);
            SetLayeredWindowAttributes(hwnd, 0, alpha, LWA_ALPHA);
        }
        catch { }

        try
        {
            _webView.CoreWebView2?.ExecuteScriptAsync($"document.body.style.fontSize='{fontSize}px';");
        }
        catch { }
    }

    public void AddMessage(string html)
    {
        html = ReplaceBadges(html, _fontSize);
        int msgId = Interlocked.Increment(ref _nextMsgId) - 1;
        string wrapped = $"<div id=\"msg_{msgId}\">{html}</div>";
        _htmlContent += wrapped;
        AppendHtml(wrapped);
        ScheduleScroll();
    }

    public void AddRedeem(string user, string reward, string cost)
    {
        int size = Math.Max(14, _fontSize + 2);
        string pts = cost ?? "";
        string svg = "<svg width=\"24\" height=\"24\" viewBox=\"0 0 24 24\">"
            + "<path d=\"M12 5v2a5 5 0 0 1 5 5h2a7 7 0 0 0-7-7Z\"></path>"
            + "<path fill-rule=\"evenodd\" d=\"M1 12C1 5.925 5.925 1 12 1s11 4.925 11 11-4.925 11-11 11S1 18.075 1 12Zm11 9a9 9 0 1 1 0-18 9 9 0 0 1 0 18Z\" clip-rule=\"evenodd\"></path>"
            + "</svg>";

        string banner =
            "<div style=\"padding:10px; margin:6px 0; background:linear-gradient(90deg,#fff6d6,#ffe680);border-radius:6px; border:1px solid #f0c070;\">" +
            "<div style=\"display:flex; align-items:center; gap:10px;\">" +
            $"<div style=\"width:36px;height:36px;flex:0 0 36px;\">{svg}</div>" +
            $"<div style=\"flex:1; color:#1b1b1b; font-size:{size}px; font-weight:700;\">" +
            $"{user} <span style=\"font-weight:600;\">redeemed</span> <span style=\"color:#b35a00;\">{reward}</span>" +
            "</div>" +
            $"<div style=\"flex:0 0 auto; font-weight:800; color:#b35a00; font-size:{size}px;\">{pts}</div>" +
            "</div></div>";

        _htmlContent += banner;
        AppendHtml(banner);
        ScheduleScroll();
    }

    public void RemoveMessageByUser(string username)
    {
        if (_webView.CoreWebView2 == null) return;

        string escaped = username.Replace("'", "\\'").Replace("\\", "\\\\");
        string js =
            "(function(){var msgs=document.querySelectorAll('#messages > div');" +
            "for(var i=0;i<msgs.length;i++){" +
            $"if(msgs[i].innerText.indexOf('{escaped}')!==-1){{msgs[i].remove();}}" +
            "}})();";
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
        _htmlContent = "";
        _nextMsgId = 0;
        _setHtml("");
    }

    public void InsertLinkPreview(string url, string title, string description)
    {
        if (string.IsNullOrEmpty(title) && string.IsNullOrEmpty(description)) return;

        string safeTitle = System.Net.WebUtility.HtmlEncode(title);
        string safeDesc = System.Net.WebUtility.HtmlEncode(description);

        string preview =
            "<div style=\"margin-left: 20px; padding: 8px; background-color: rgba(100,100,100,0.3); border-left: 3px solid #888; font-size: 11px; margin-top: 4px;\">" +
            $"<b>{safeTitle}</b><br/>{safeDesc}" +
            "</div>";

        _htmlContent += preview;
        AppendHtml(preview);
        ScheduleScroll();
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
