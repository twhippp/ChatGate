using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace ChatGate.Services;

internal static class OverlaySanitizer
{
    private static readonly HashSet<string> AllowedTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "b", "strong", "i", "em", "span", "img", "svg", "path", "br", "div"
    };

    private static readonly HashSet<string> VoidTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "br", "img", "path"
    };

    private static readonly HashSet<string> ScriptLikeTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "script", "style", "iframe", "object", "embed", "noscript", "template", "form", "math", "base", "link", "meta"
    };

    private static readonly Regex ColorRegex = new(
        @"^(?:#[0-9a-fA-F]{3,8}|rgba?\([0-9.,%\s]+\)|hsla?\([0-9.,%\s]+\)|[a-zA-Z]+)$",
        RegexOptions.Compiled);

    private static readonly Regex PathRegex = new(
        @"^[MmZzLlHhVvCcSsQqTtAa0-9.,+\-eE\s]+$",
        RegexOptions.Compiled);

    private static readonly Regex NumberRegex = new(
        @"^[0-9]+(?:\.[0-9]+)?(?:px|em|rem|%)?$",
        RegexOptions.Compiled);

    private static readonly Regex BoxRegex = new(
        @"^[0-9]+(?:\.[0-9]+)?(?:px|em|rem|%)?(?:\s+[0-9]+(?:\.[0-9]+)?(?:px|em|rem|%)?){0,3}$",
        RegexOptions.Compiled);

    private static readonly Regex BorderRegex = new(
        @"^[0-9]+px\s+(?:solid|dashed|dotted)\s+(?:#[0-9a-fA-F]{3,8}|rgba?\([0-9.,%\s]+\)|hsla?\([0-9.,%\s]+\)|[a-zA-Z]+)$",
        RegexOptions.Compiled);

    private static readonly Regex ViewBoxRegex = new(
        @"^[0-9.\-]+(?:\s+[0-9.\-]+){3}$",
        RegexOptions.Compiled);

    private static readonly Regex Base64Regex = new(
        @"^[A-Za-z0-9+/=\s]+$",
        RegexOptions.Compiled);

    // A Twitch message id: what a single-message delete targets.
    private static readonly Regex MessageIdRegex = new(
        @"^[A-Za-z0-9-]{1,64}$",
        RegexOptions.Compiled);

    public static string Sanitize(string? html)
    {
        if (string.IsNullOrEmpty(html)) return "";

        var output = new StringBuilder(html.Length + 32);
        var open = new Stack<string>();
        int i = 0;

        while (i < html.Length)
        {
            if (html[i] != '<')
            {
                int next = html.IndexOf('<', i);
                if (next < 0) next = html.Length;
                output.Append(WebUtility.HtmlEncode(html.Substring(i, next - i)));
                i = next;
                continue;
            }

            if (StartsWith(html, i, "<!--"))
            {
                int end = html.IndexOf("-->", i + 4, StringComparison.Ordinal);
                i = end < 0 ? html.Length : end + 3;
                continue;
            }

            if (i + 1 < html.Length && (html[i + 1] == '!' || html[i + 1] == '?'))
            {
                int end = html.IndexOf('>', i + 2);
                i = end < 0 ? html.Length : end + 1;
                continue;
            }

            bool closing = i + 1 < html.Length && html[i + 1] == '/';
            int nameStart = i + (closing ? 2 : 1);
            if (nameStart >= html.Length || !char.IsLetter(html[nameStart]))
            {
                output.Append("&lt;");
                i++;
                continue;
            }

            int nameEnd = nameStart;
            while (nameEnd < html.Length &&
                   (char.IsLetterOrDigit(html[nameEnd]) || html[nameEnd] is '-' or ':'))
                nameEnd++;

            string tag = html.Substring(nameStart, nameEnd - nameStart).ToLowerInvariant();
            int tagEnd = FindTagEnd(html, nameEnd);
            if (tagEnd < 0)
            {
                output.Append("&lt;");
                i++;
                continue;
            }

            string rawTag = html.Substring(i, tagEnd - i + 1);

            if (ScriptLikeTags.Contains(tag))
            {
                int close = html.IndexOf("</" + tag + ">", tagEnd + 1, StringComparison.OrdinalIgnoreCase);
                if (close < 0)
                {
                    output.Append(WebUtility.HtmlEncode(rawTag));
                    i = tagEnd + 1;
                    continue;
                }

                int closeEnd = html.IndexOf('>', close + 2);
                if (closeEnd < 0) closeEnd = html.Length - 1;
                output.Append(WebUtility.HtmlEncode(html.Substring(i, closeEnd - i + 1)));
                i = closeEnd + 1;
                continue;
            }

            if (closing)
            {
                if (AllowedTags.Contains(tag) && open.Contains(tag))
                {
                    while (open.Count > 0)
                    {
                        string current = open.Pop();
                        output.Append("</").Append(current).Append('>');
                        if (current == tag) break;
                    }
                }
                else
                {
                    output.Append(WebUtility.HtmlEncode(rawTag));
                }

                i = tagEnd + 1;
                continue;
            }

            if (!AllowedTags.Contains(tag))
            {
                output.Append(WebUtility.HtmlEncode(rawTag));
                i = tagEnd + 1;
                continue;
            }

            string inside = html.Substring(nameEnd, tagEnd - nameEnd);
            bool selfClosing = inside.TrimEnd().EndsWith('/');
            var attrs = ParseAttributes(inside);

            string? safeTag = BuildTag(tag, attrs, selfClosing);
            if (safeTag == null)
            {
                output.Append(WebUtility.HtmlEncode(rawTag));
            }
            else
            {
                output.Append(safeTag);
                if (!selfClosing && !VoidTags.Contains(tag)) open.Push(tag);
            }

            i = tagEnd + 1;
        }

        while (open.Count > 0)
            output.Append("</").Append(open.Pop()).Append('>');

        return output.ToString();
    }

    private static string? BuildTag(string tag, Dictionary<string, string> attrs, bool selfClosing)
    {
        if (tag == "br") return "<br>";

        if (tag == "img")
        {
            if (!attrs.TryGetValue("src", out string? src) || !IsSafeImageSource(src))
            {
                if (attrs.TryGetValue("alt", out string? fallback) && !string.IsNullOrWhiteSpace(fallback))
                    return WebUtility.HtmlEncode(fallback) + " ";
                return null;
            }

            var image = new StringBuilder("<img src=\"");
            image.Append(WebUtility.HtmlEncode(src)).Append('"');

            if (attrs.TryGetValue("alt", out string? alt))
                image.Append(" alt=\"").Append(WebUtility.HtmlEncode(alt)).Append('"');

            AppendNumericAttribute(image, "width", attrs);
            AppendNumericAttribute(image, "height", attrs);
            image.Append('>');
            return image.ToString();
        }

        if (tag == "svg")
        {
            var svg = new StringBuilder("<svg");
            AppendSvgAttribute(svg, "viewBox", attrs, value => ViewBoxRegex.IsMatch(value));
            AppendSvgAttribute(svg, "width", attrs, value => NumberRegex.IsMatch(value));
            AppendSvgAttribute(svg, "height", attrs, value => NumberRegex.IsMatch(value));
            AppendSvgAttribute(svg, "xmlns", attrs,
                value => string.Equals(value, "http://www.w3.org/2000/svg", StringComparison.OrdinalIgnoreCase));
            AppendSvgAttribute(svg, "fill", attrs, IsSafeColor);
            AppendSvgAttribute(svg, "style", attrs, value => SanitizeStyle(value).Length > 0);
            svg.Append(selfClosing ? "/>" : ">");
            return svg.ToString();
        }

        if (tag == "path")
        {
            if (!attrs.TryGetValue("d", out string? data) || !PathRegex.IsMatch(data)) return null;

            var path = new StringBuilder("<path d=\"");
            path.Append(WebUtility.HtmlEncode(data)).Append('"');
            AppendSvgAttribute(path, "fill", attrs, IsSafeColor);
            AppendSvgAttribute(path, "style", attrs, value => SanitizeStyle(value).Length > 0);
            path.Append("/>");
            return path.ToString();
        }

        string style = attrs.TryGetValue("style", out string? rawStyle)
            ? SanitizeStyle(rawStyle)
            : "";

        var safe = new StringBuilder("<").Append(tag);
        if (style.Length > 0)
            safe.Append(" style=\"").Append(WebUtility.HtmlEncode(style)).Append('"');
        AppendMessageIdAttribute(safe, attrs);
        safe.Append('>');
        return safe.ToString();
    }

    // Without this attribute a moderator's single-message delete cannot find the line;
    // only a message-id shape is kept, so it cannot carry markup.
    private static void AppendMessageIdAttribute(StringBuilder tag, Dictionary<string, string> attrs)
    {
        if (!attrs.TryGetValue("data-cg-msg", out string? value)) return;
        if (!MessageIdRegex.IsMatch(value)) return;
        tag.Append(" data-cg-msg=\"").Append(WebUtility.HtmlEncode(value)).Append('"');
    }

    private static void AppendSvgAttribute(
        StringBuilder tag,
        string name,
        Dictionary<string, string> attrs,
        Func<string, bool> validate)
    {
        if (!attrs.TryGetValue(name, out string? value) || !validate(value)) return;
        tag.Append(' ').Append(name).Append("=\"").Append(WebUtility.HtmlEncode(value)).Append('"');
    }

    private static void AppendNumericAttribute(
        StringBuilder tag,
        string name,
        Dictionary<string, string> attrs)
    {
        if (!attrs.TryGetValue(name, out string? value)) return;
        if (!int.TryParse(value, out int number) || number is < 1 or > 512) return;
        tag.Append(' ').Append(name).Append("=\"").Append(number).Append('"');
    }

    private static Dictionary<string, string> ParseAttributes(string source)
    {
        var attrs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int i = 0;

        while (i < source.Length)
        {
            while (i < source.Length && char.IsWhiteSpace(source[i])) i++;
            if (i >= source.Length || source[i] == '/') break;

            int nameStart = i;
            while (i < source.Length &&
                   (char.IsLetterOrDigit(source[i]) || source[i] is '-' or '_' or ':'))
                i++;
            if (i == nameStart)
            {
                i++;
                continue;
            }

            string name = source.Substring(nameStart, i - nameStart);
            while (i < source.Length && char.IsWhiteSpace(source[i])) i++;

            if (i >= source.Length || source[i] != '=')
            {
                attrs[name] = "";
                continue;
            }

            i++;
            while (i < source.Length && char.IsWhiteSpace(source[i])) i++;
            if (i >= source.Length) break;

            string value;
            if (source[i] is '\'' or '"')
            {
                char quote = source[i++];
                int start = i;
                while (i < source.Length && source[i] != quote) i++;
                value = source.Substring(start, i - start);
                if (i < source.Length) i++;
            }
            else
            {
                int start = i;
                while (i < source.Length && !char.IsWhiteSpace(source[i]) && source[i] != '/') i++;
                value = source.Substring(start, i - start);
            }

            attrs[name] = value;
        }

        return attrs;
    }

    private static string SanitizeStyle(string? css)
    {
        if (string.IsNullOrWhiteSpace(css)) return "";
        if (css.Contains("url(", StringComparison.OrdinalIgnoreCase) ||
            css.Contains("expression", StringComparison.OrdinalIgnoreCase) ||
            css.Contains("javascript:", StringComparison.OrdinalIgnoreCase) ||
            css.Contains("@import", StringComparison.OrdinalIgnoreCase) ||
            css.Contains("behavior:", StringComparison.OrdinalIgnoreCase) ||
            css.Contains("-moz-binding", StringComparison.OrdinalIgnoreCase) ||
            css.Contains("var(", StringComparison.OrdinalIgnoreCase))
            return "";

        var safe = new StringBuilder();
        foreach (string declaration in css.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            int colon = declaration.IndexOf(':');
            if (colon <= 0) continue;

            string property = declaration.Substring(0, colon).Trim().ToLowerInvariant();
            string value = declaration.Substring(colon + 1).Trim();
            if (!IsSafeStyleValue(property, value)) continue;

            if (safe.Length > 0) safe.Append(';');
            safe.Append(property).Append(':').Append(value);
        }

        if (safe.Length > 0) safe.Append(';');
        return safe.ToString();
    }

    private static bool IsSafeStyleValue(string property, string value)
    {
        if (value.Length == 0 || value.Length > 160) return false;
        if (value.Contains('<') || value.Contains('>') || value.Contains('\\') ||
            value.Contains("url(", StringComparison.OrdinalIgnoreCase) ||
            value.Contains("expression", StringComparison.OrdinalIgnoreCase) ||
            value.Contains("javascript:", StringComparison.OrdinalIgnoreCase) ||
            value.Contains("var(", StringComparison.OrdinalIgnoreCase))
            return false;

        return property switch
        {
            "color" or "background-color" or "fill" or "border-color" => IsSafeColor(value),
            "font-weight" => Regex.IsMatch(value, @"^(?:normal|bold|bolder|lighter|[1-9]00)$",
                RegexOptions.IgnoreCase),
            "font-style" => Regex.IsMatch(value, @"^(?:normal|italic|oblique)$", RegexOptions.IgnoreCase),
            "font-size" or "line-height" or "gap" => NumberRegex.IsMatch(value),
            "padding" or "margin" or "margin-left" or "margin-top" or "border-radius" => BoxRegex.IsMatch(value),
            "border" or "border-left" => BorderRegex.IsMatch(value),
            "display" => Regex.IsMatch(value, @"^(?:inline|block|inline-block|flex|inline-flex|none)$",
                RegexOptions.IgnoreCase),
            "align-items" => Regex.IsMatch(value, @"^(?:center|flex-start|flex-end|stretch|baseline)$",
                RegexOptions.IgnoreCase),
            "vertical-align" => Regex.IsMatch(value, @"^(?:middle|top|bottom|baseline|text-top|text-bottom)$",
                RegexOptions.IgnoreCase),
            "text-align" => Regex.IsMatch(value, @"^(?:left|right|center)$", RegexOptions.IgnoreCase),
            "text-decoration" => Regex.IsMatch(value, @"^(?:none|underline|line-through)$", RegexOptions.IgnoreCase),
            "white-space" => Regex.IsMatch(value, @"^(?:normal|nowrap|pre|pre-wrap)$", RegexOptions.IgnoreCase),
            "overflow-wrap" => Regex.IsMatch(value, @"^(?:normal|break-word|anywhere)$", RegexOptions.IgnoreCase),
            _ => false
        };
    }

    private static bool IsSafeColor(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        if (string.Equals(value.Trim(), "transparent", StringComparison.OrdinalIgnoreCase)) return true;
        return ColorRegex.IsMatch(value.Trim());
    }

    private static bool IsSafeImageSource(string? src)
    {
        if (string.IsNullOrWhiteSpace(src)) return false;
        src = src.Trim();

        if (src.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
        {
            int comma = src.IndexOf(";base64,", StringComparison.OrdinalIgnoreCase);
            if (comma <= 0) return false;

            string mime = src.Substring("data:image/".Length, comma - "data:image/".Length);
            if (mime is not ("png" or "jpeg" or "jpg" or "gif" or "webp")) return false;

            string base64 = src.Substring(comma + ";base64,".Length);
            return base64.Length is > 0 and <= 3_000_000 && Base64Regex.IsMatch(base64);
        }

        if (!Uri.TryCreate(src, UriKind.Absolute, out Uri? uri)) return false;
        if (uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort) return false;
        if (!string.IsNullOrEmpty(uri.UserInfo)) return false;

        string host = uri.Host.ToLowerInvariant();
        string path = uri.AbsolutePath;

        return host switch
        {
            "static-cdn.jtvnw.net" =>
                path.StartsWith("/emoticons/", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith("/badges/", StringComparison.OrdinalIgnoreCase),
            "files.kick.com" => path.StartsWith("/emotes/", StringComparison.OrdinalIgnoreCase),
            "cdn.7tv.app" or "cdn.betterttv.net" or "cdn.frankerfacez.com" => true,
            _ => false
        };
    }

    private static bool IsInternalNavigation(string? uri)
    {
        if (string.IsNullOrEmpty(uri)) return false;
        return uri.StartsWith("about:blank", StringComparison.OrdinalIgnoreCase) ||
               uri.StartsWith("data:text/html", StringComparison.OrdinalIgnoreCase);
    }

    private static int FindTagEnd(string html, int start)
    {
        bool singleQuote = false;
        bool doubleQuote = false;

        for (int i = start; i < html.Length; i++)
        {
            char c = html[i];
            if (c == '\'' && !doubleQuote) singleQuote = !singleQuote;
            else if (c == '"' && !singleQuote) doubleQuote = !doubleQuote;
            else if (c == '>' && !singleQuote && !doubleQuote) return i;
        }

        return -1;
    }

    private static bool StartsWith(string text, int index, string value) =>
        index + value.Length <= text.Length &&
        string.CompareOrdinal(text, index, value, 0, value.Length) == 0;
}
