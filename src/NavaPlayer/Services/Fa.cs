using System.Globalization;
using System.Text;

namespace NavaPlayer.Services;

/// <summary>Formatting for the interface language: digits, durations, sizes, dates (Persian or English).</summary>
public static class Fa
{
    private const string PersianDigits = "۰۱۲۳۴۵۶۷۸۹";

    public static bool UsePersianDigits => !L.En && SettingsService.Current.PersianDigits;

    public static string Digits(string s)
    {
        if (!UsePersianDigits || string.IsNullOrEmpty(s)) return s;
        return AlwaysDigits(s);
    }

    /// <summary>Persian digits, and "٫" as the decimal separator between digits (۲٫۵); unchanged in English.</summary>
    public static string AlwaysDigits(string s)
    {
        if (L.En) return s;
        var sb = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            var ch = s[i];
            if (ch is >= '0' and <= '9') sb.Append(PersianDigits[ch - '0']);
            else if (ch == '.' && i > 0 && i < s.Length - 1 && char.IsAsciiDigit(s[i - 1]) && char.IsAsciiDigit(s[i + 1])) sb.Append('٫');
            else sb.Append(ch);
        }
        return sb.ToString();
    }

    public static string Num(double v, string format = "0") => Digits(v.ToString(format, CultureInfo.InvariantCulture));

    /// <summary>1:02:03 / 02:03 style timecode.</summary>
    public static string Time(double seconds, bool forceHours = false)
    {
        if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0) seconds = 0;
        var t = TimeSpan.FromSeconds(Math.Floor(seconds));
        var s = t.TotalHours >= 1 || forceHours
            ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}"
            : $"{t.Minutes:00}:{t.Seconds:00}";
        return Digits(s);
    }

    /// <summary>Human friendly duration: «۱ ساعت و ۱۲ دقیقه».</summary>
    public static string Duration(double seconds)
    {
        if (seconds <= 0 || double.IsNaN(seconds)) return "";
        var t = TimeSpan.FromSeconds(seconds);
        if (L.En)
        {
            if (t.TotalHours >= 1) return $"{(int)t.TotalHours} h" + (t.Minutes > 0 ? $" {t.Minutes} min" : "");
            if (t.TotalMinutes >= 1) return $"{(int)t.TotalMinutes} min";
            return $"{t.Seconds} s";
        }
        if (t.TotalHours >= 1)
            return Digits($"{(int)t.TotalHours}") + " ساعت" + (t.Minutes > 0 ? " و " + Digits(t.Minutes.ToString()) + " دقیقه" : "");
        if (t.TotalMinutes >= 1) return Digits(((int)t.TotalMinutes).ToString()) + " دقیقه";
        return Digits(t.Seconds.ToString()) + " ثانیه";
    }

    public static string Size(long bytes)
    {
        string[] units = L.En ? new[] { "bytes", "KB", "MB", "GB" } : new[] { "بایت", "کیلوبایت", "مگابایت", "گیگابایت" };
        double v = bytes;
        int u = 0;
        while (v >= 1024 && u < units.Length - 1) { v /= 1024; u++; }
        return Num(v, u == 0 ? "0" : "0.#") + " " + units[u];
    }

    /// <summary>
    /// "TED · ۱۴ دقیقه" style meta line. Persian digits are bidi class EN, so after a Latin word they
    /// would join its LTR run ("TED · ۱۴" + "دقیقه"); RLMs around the separator keep each part in place.
    /// </summary>
    public static string Join(IEnumerable<string?> parts) =>
        string.Join(L.Sep, parts.Where(p => !string.IsNullOrWhiteSpace(p)));

    public static string Percent(double fraction) => Num(Math.Round(fraction * 100)) + (L.En ? "%" : "٪");

    private const char Lre = (char)0x202A, Pdf = (char)0x202C, Lrm = (char)0x200E;

    /// <summary>
    /// Keeps a Latin phrase in one piece inside Persian text: without it "...And the Bag's in the
    /// River" after «قسمت ۳ — » shows its leading dots at the wrong end, and "ffmpeg-8.1.2" its parts reversed.
    /// </summary>
    public static string Ltr(string s)
    {
        if (L.En) return s;
        var first = s.FirstOrDefault(char.IsLetter);
        bool rtl = first is >= (char)0x0590 and <= (char)0x08FF or >= (char)0xFB1D and <= (char)0xFEFC;
        return string.IsNullOrEmpty(s) || rtl ? s : Run(s);
    }

    // WPF does not follow the embedding marks alone: a sign beside a digit still takes the paragraph's direction,
    // so "4K/8K" reads "8K/4K". Marks on both sides of such a sign hold it in place.
    private static readonly System.Text.RegularExpressions.Regex SignAtDigit = new("(?<=[0-9])[^A-Za-z0-9]+|[^A-Za-z0-9]+(?=[0-9])");
    private static string Run(string latin) => $"{Lre}{Lrm}{SignAtDigit.Replace(latin, m => Lrm + m.Value + Lrm)}{Lrm}{Pdf}";

    private static readonly System.Text.RegularExpressions.Regex MixedToken = new(
        "(?<![A-Za-z0-9])(?=[A-Za-z0-9/+.-]*[A-Za-z])(?=[A-Za-z0-9/+.-]*(?:[0-9][/+.-]|[/+.-][0-9]))[A-Za-z0-9]+(?:[/+.-][A-Za-z0-9]+)+");

    /// <summary>A Persian interface text in which every "4K/8K", "SHA-256" or "Ctrl+0" keeps its order.</summary>
    public static string KeepTokens(string persian) => MixedToken.Replace(persian, m => Run(m.Value));

    private static readonly string[] JalaliMonths =
        { "فروردین", "اردیبهشت", "خرداد", "تیر", "مرداد", "شهریور", "مهر", "آبان", "آذر", "دی", "بهمن", "اسفند" };

    /// <summary>"2008-01-20" → «۳۰ دی ۱۳۸۶», or "Jan 20, 2008" in English (null for anything that is not an ISO date).</summary>
    public static string? JalaliDate(string? isoDate)
    {
        if (!DateTime.TryParseExact(isoDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return null;
        if (L.En) return d.ToString("MMM d, yyyy", CultureInfo.GetCultureInfo("en-US"));
        var pc = new PersianCalendar();
        return Digits(pc.GetDayOfMonth(d).ToString(CultureInfo.InvariantCulture)) + " " + JalaliMonths[pc.GetMonth(d) - 1] + " "
               + Digits(pc.GetYear(d).ToString(CultureInfo.InvariantCulture));
    }

    public static string Ago(DateTime when)
    {
        var d = DateTime.Now - when;
        if (L.En)
        {
            if (d.TotalMinutes < 1) return "just now";
            if (d.TotalHours < 1) return Plural((int)d.TotalMinutes, "minute") + " ago";
            if (d.TotalDays < 1) return Plural((int)d.TotalHours, "hour") + " ago";
            if (d.TotalDays < 30) return Plural((int)d.TotalDays, "day") + " ago";
            return when.ToString("MMM d, yyyy", CultureInfo.GetCultureInfo("en-US"));
        }
        if (d.TotalMinutes < 1) return "همین حالا";
        if (d.TotalHours < 1) return Digits(((int)d.TotalMinutes).ToString()) + " دقیقه پیش";
        if (d.TotalDays < 1) return Digits(((int)d.TotalHours).ToString()) + " ساعت پیش";
        if (d.TotalDays < 30) return Digits(((int)d.TotalDays).ToString()) + " روز پیش";
        return Digits(when.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture));
    }

    /// <summary>"1 episode", "3 episodes" (English); the Persian noun never changes with the number.</summary>
    public static string Plural(long n, string one, string? many = null) =>
        n.ToString(CultureInfo.InvariantCulture) + " " + (n == 1 ? one : many ?? one + "s");
}
