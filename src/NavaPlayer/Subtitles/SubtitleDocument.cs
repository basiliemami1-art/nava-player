using System.Globalization;

namespace NavaPlayer.Subtitles;

public sealed class EditableCue
{
    public double Start { get; set; }
    public double End { get; set; }
    public string Text { get; set; } = "";
}

public static class SubtitleDocument
{
    public static List<SubtitleCue> Validate(IEnumerable<EditableCue> cues)
    {
        var result = cues.Select(c => new SubtitleCue(c.Start, c.End, c.Text ?? "")).OrderBy(c => c.Start).ToList();
        if (result.Count == 0) throw new ArgumentException(L.T("زیرنویس خالی است.", "The subtitles are empty."));
        if (result.Any(c => !double.IsFinite(c.Start) || !double.IsFinite(c.End) || c.Start < 0 || c.End <= c.Start))
            throw new ArgumentException(L.T("زمان پایان هر ردیف باید بعد از شروع باشد؛ زمان منفی هم مجاز نیست.", "Each row's end time must come after its start; negative times aren't allowed either."));
        return result;
    }
    public static (double Ratio, double Offset) TwoPoints(double subtitle1, double video1, double subtitle2, double video2)
    {
        if (!new[] { subtitle1, video1, subtitle2, video2 }.All(double.IsFinite) || subtitle2 <= subtitle1 || video2 <= video1)
            throw new ArgumentException(L.T("نقطهٔ دوم باید بعد از نقطهٔ اول باشد؛ در هر دو زمان زیرنویس و ویدیو.", "The second point must come after the first, in both the subtitle and the video times."));
        double ratio = (video2 - video1) / (subtitle2 - subtitle1);
        if (ratio is < 0.1 or > 10) throw new ArgumentException(L.T("فاصلهٔ دو نقطه نامعتبر است؛ دو جملهٔ دورتر از هم انتخاب کنید.", "The distance between the two points isn't valid; choose two lines further apart."));
        return (ratio, video1 - subtitle1 * ratio);
    }
    public static double ParseTime(string text)
    {
        text = string.Concat(text.Trim().Select(c => c is >= '۰' and <= '۹' ? (char)('0' + c - '۰') : c is >= '٠' and <= '٩' ? (char)('0' + c - '٠') : c)).Replace('٫', '.').Replace(',', '.');
        if (text.Contains(':') && TimeSpan.TryParse(text, CultureInfo.InvariantCulture, out var time) && time.TotalSeconds >= 0) return time.TotalSeconds;
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds) && double.IsFinite(seconds) && seconds >= 0) return seconds;
        throw new ArgumentException(L.T("زمان را به ثانیه یا به شکل 00:01:23.500 وارد کنید.", "Enter the time in seconds or as 00:01:23.500."));
    }
}
