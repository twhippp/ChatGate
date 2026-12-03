using System.Text.RegularExpressions;
using ChatGate.Models;

namespace ChatGate.Services;

// The rules Twitch and Kick must agree on. The role bypass order and the Twitch-only
// substantive check stay in their services, where the two platforms differ.
public static partial class MessageFilter
{
    public enum Decision
    {
        None,
        Show,
        Hide
    }

    private static readonly HashSet<string> QuestionWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "who", "what", "when", "where", "why", "how", "is", "are", "am", "do", "does", "did",
        "can", "could", "would", "will", "should", "which", "whom", "whose"
    };

    private static readonly Regex WordPattern = WordRegex();

    public static Decision CheckUserAndWords(string user, string message, FilterSettings filters, bool isFiltering)
    {
        if (filters.UserBlacklist.Any(u => string.Equals(u, user, StringComparison.OrdinalIgnoreCase)))
            return Decision.Hide;
        if (filters.UserWhitelist.Any(u => string.Equals(u, user, StringComparison.OrdinalIgnoreCase)))
            return Decision.Show;

        string msgLower = message.ToLowerInvariant();
        foreach (string word in filters.AlwaysBlockWords)
        {
            if (msgLower.Contains(word.ToLowerInvariant())) return Decision.Hide;
        }

        if (isFiltering)
        {
            foreach (string word in filters.VolumeBlockWords)
            {
                if (msgLower.Contains(word.ToLowerInvariant())) return Decision.Hide;
            }
        }

        return Decision.None;
    }

    // A question, or a message at least as long as the minimum, passes the volume gate.
    public static bool AllowsQuestionOrLength(string message, FilterSettings filters)
    {
        string msgLower = message.ToLowerInvariant();
        var tokens = WordPattern.Matches(msgLower);

        if (filters.AllowQuestions && tokens.Count > 0 &&
            (QuestionWords.Contains(tokens[0].Value) || msgLower.Contains('?')))
            return true;

        return filters.MinWords > 0 && tokens.Count >= filters.MinWords;
    }

    [GeneratedRegex(@"\b\w+\b")]
    private static partial Regex WordRegex();
}
