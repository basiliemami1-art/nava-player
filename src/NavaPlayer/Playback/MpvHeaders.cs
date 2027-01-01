namespace NavaPlayer.Playback;

/// <summary>Request headers in the form mpv's <c>http-header-fields</c> list wants.</summary>
internal static class MpvHeaders
{
    /// <summary>One value for the whole list: mpv splits at commas, except after a backslash.</summary>
    public static string List(IEnumerable<KeyValuePair<string, string>> headers) =>
        string.Join(",", headers.Where(h => Clean(h.Key) && Clean(h.Value)).Select(h => (h.Key + ": " + h.Value).Replace(",", "\\,")));

    /// <summary>A line break inside a header would start another one.</summary>
    private static bool Clean(string s) => s.IndexOfAny(new[] { '\r', '\n', '\0' }) < 0;
}
