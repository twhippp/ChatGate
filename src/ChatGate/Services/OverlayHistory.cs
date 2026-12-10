namespace ChatGate.Services;

// The overlay keeps a bounded number of lines for memory and DOM size. Trimming
// must drop the oldest lines: the old cap cleared the whole log, so the newest
// message vanished a moment after it arrived and only the next one showed.
public static class OverlayHistory
{
    public const int MaxLines = 500;
    public const int KeepLines = 400;

    // Removes the oldest lines and returns how many went, so the page can drop
    // the same lines and stay in step with the stored HTML.
    public static int Trim(List<string> lines)
    {
        if (lines.Count <= MaxLines) return 0;

        int drop = lines.Count - KeepLines;
        lines.RemoveRange(0, drop);
        return drop;
    }
}
