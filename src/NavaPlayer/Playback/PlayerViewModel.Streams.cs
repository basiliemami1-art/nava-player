using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using NavaPlayer.Services;

namespace NavaPlayer.Playback;

/// <summary>
/// Picture quality and audio language of a resolved stream (YouTube and other yt-dlp sites), changed
/// while it plays: the stream is reopened at the same second with the new picture/sound pair, like
/// YouTube's own player does. (Adding the new stream as an extra mpv track looked smoother but mpv's
/// buffering only watches the main stream: a side track that falls behind makes the sound stutter
/// instead of pausing to buffer.) Subtitle/audio delay and the Persian subtitles carry over.
/// </summary>
public sealed partial class PlayerViewModel
{
    public sealed record QualityOption(string FormatId, string Label, string Detail, bool IsCurrent);
    public sealed record AudioLanguageOption(string FormatId, string Label, bool IsCurrent);

    /// <summary>Short text for the quality button ("1080p", "4K").</summary>
    [ObservableProperty] private string _qualityLabel = "";
    [ObservableProperty] private bool _hasStreamChoices;

    /// <summary>Heights offered as the default quality (Settings ← YouTube, and "make default" in the menu).</summary>
    public static readonly int[] DefaultQualities = { 2160, 1440, 1080, 720, 480, 360 };

    /// <summary>Height of the picture stream playing now (0 when not a resolved stream).</summary>
    public int CurrentQualityHeight => Streams is { } r ? CurrentVideo(r)?.Height ?? r.PlayingHeight : 0;

    private sealed record CarryOver(bool PersianOn, double SubDelay, double AudioDelay, string? Sid);
    private CarryOver? _carryOver;
    /// <summary>Busy text for the next open ("تغییر کیفیت…" instead of "در حال اتصال…").</summary>
    private string? _reopenText;

    private static readonly CompareInfo FaCompare = CultureInfo.GetCultureInfo("fa-IR").CompareInfo;

    private ResolvedMedia? Streams => HasMedia && _current is { Kind: not MediaKind.File, Resolved: { } r } ? r : null;

    public IReadOnlyList<QualityOption> QualityOptions
    {
        get
        {
            if (IsChannelMode && HasTvVariants)
                return new[] { new QualityOption("tv:0", L.T("خودکار", "Auto"), "", LockedTvTrack == 0),
                    new QualityOption("tv:-1", L.T("بالاترین کیفیت", "Highest quality"), TvVariants[^1].Height + "p", LockedTvTrack == HighestTvQuality) }
                    .Concat(TvVariants.Reverse().Select(t => new QualityOption("tv:" + t.Id, t.Height + "p",
                        t.HlsRate > 0 ? Fa.Num(t.HlsRate / 1e6, "0.##") + " Mbps" : "", LockedTvTrack == t.Id))).ToList();
            if (Streams is not { } r || r.VideoChoices.Count < 2) return Array.Empty<QualityOption>();
            var current = CurrentVideo(r);
            double audioKbps = CurrentAudio(r)?.Kbps is > 0 and var k ? k : 128;
            return r.VideoChoices.OrderByDescending(c => c.Height).ThenByDescending(c => c.Hdr).ThenByDescending(c => c.Premium)
                .Select(c => new QualityOption(c.FormatId, QualityText(c), DataPerHour(c.Kbps <= 0 ? 0 : c.Kbps + (c.HasAudio ? 0 : audioKbps)), c == current))
                .ToList();
        }
    }

    public IReadOnlyList<AudioLanguageOption> AudioLanguageOptions
    {
        get
        {
            if (Streams is not { } r || r.AudioChoices.Count < 2) return Array.Empty<AudioLanguageOption>();
            var current = CurrentAudio(r);
            return r.AudioChoices
                .Select(c => (Choice: c, Label: LanguageText(c)))
                .OrderByDescending(x => x.Choice.IsOriginal)
                .ThenBy(x => x.Label, Comparer<string>.Create((a, b) => FaCompare.Compare(a, b)))
                .Select(x => new AudioLanguageOption(x.Choice.FormatId, x.Label, x.Choice == current))
                .ToList();
        }
    }

    partial void OnHasMediaChanged(bool value)
    {
        OnPropertyChanged(nameof(AudioFormatHint));
        if (!value) UpdateStreamChoices();
        OnPropertyChanged(nameof(CanStop));
        OnPropertyChanged(nameof(CanTakeDub));
        OnPropertyChanged(nameof(HasDubs));
        OnPropertyChanged(nameof(CanBookmark));
        OnPropertyChanged(nameof(CanRecordLive));
    }

    partial void OnIsResolvingChanged(bool value) => OnPropertyChanged(nameof(CanStop));

    /// <summary>Something plays or is being prepared (Stop also cancels a link still opening).</summary>
    public bool CanStop => HasMedia || IsResolving;

    /// <summary>After a file opens.</summary>
    private void UpdateStreamChoices()
    {
        var r = Streams;
        if (HasMedia && IsChannelMode && HasTvVariants)
        {
            HasStreamChoices = true;
            QualityLabel = TvVariants.FirstOrDefault(t => t.IsSelected)?.Height is int h ? h + "p" : L.T("کیفیت", "Quality");
            OnPropertyChanged(nameof(QualityOptions));
            return;
        }
        HasStreamChoices = r != null && (r.VideoChoices.Count > 1 || r.AudioChoices.Count > 1);
        QualityLabel = r == null ? "" : CurrentVideo(r) is { } c ? ShortQuality(c.Height, c.Hdr) : r.PlayingHeight > 0 ? ShortQuality(r.PlayingHeight, r.PlayingHdr) : "";
        OnPropertyChanged(nameof(QualityOptions));
        OnPropertyChanged(nameof(AudioLanguageOptions));
    }

    private static StreamChoice? CurrentVideo(ResolvedMedia r) =>
        r.VideoChoices.FirstOrDefault(c => c.FormatId == r.VideoFormatId)
        ?? r.VideoChoices.FirstOrDefault(c => c.Height == r.PlayingHeight && c.Hdr == r.PlayingHdr && !c.Premium);

    private static StreamChoice? CurrentAudio(ResolvedMedia r) =>
        r.AudioChoices.FirstOrDefault(c => c.FormatId == r.AudioFormatId)
        ?? r.AudioChoices.FirstOrDefault(c => c.Language == r.PlayingLanguage);

    // ------------------------------------------------------------ switching

    public void SetVideoChoice(string formatId)
    {
        if (IsChannelMode && formatId.StartsWith("tv:", StringComparison.Ordinal) &&
            long.TryParse(formatId.AsSpan(3), out long id)) { SetTvQuality(id); return; }
        var item = _current;
        if (Streams is not { } r || item == null || r.VideoChoices.FirstOrDefault(v => v.FormatId == formatId) is not { } c) return;
        item.MaxHeight = c.Height;
        if (CurrentVideo(r) != c) SwitchVideo(item, r, c, L.T("تغییر کیفیت تصویر…", "Changing picture quality…"));
    }

    // Only a sustained empty network buffer can change an automatic representation.
    // Preserve manual picks, the selected audio language and the codec fallback.
    private bool TryLowerStreamQuality(long now, double bytesPerSecond)
    {
        var item = _current;
        if (item == null || item.MaxHeight is > 0 || SettingsService.Current.YouTubeMaxHeight > 0 ||
            Streams is not { } r || CurrentVideo(r) is not { } current ||
            (_lastNetworkSwitch != 0 && now - _lastNetworkSwitch < 60_000) ||
            DateTime.UtcNow - item.ResolvedAt > TimeSpan.FromHours(4)) return false;
        var choices = r.VideoChoices.Where(c => c.Height < current.Height && c.Url.Length > 0 &&
            (!item.AvoidAv1 || !c.Codec.StartsWith("av01", StringComparison.OrdinalIgnoreCase)) &&
            (c.HasAudio == current.HasAudio) && (current.Kbps <= 0 || c.Kbps <= 0 || c.Kbps < current.Kbps))
            .OrderByDescending(c => c.Height).ThenBy(c => c.Kbps).ToList();
        double budgetKbps = bytesPerSecond * 0.008 * 0.8 - (current.HasAudio ? 0 : CurrentAudio(r)?.Kbps ?? 128);
        var next = choices.FirstOrDefault(c => c.Kbps > 0 && c.Kbps <= budgetKbps) ?? choices.FirstOrDefault();
        if (next == null) return false;
        _lastNetworkSwitch = now;
        SwitchVideo(item, r, next, L.T("بافر شبکه خالی است؛ ادامه با کیفیت سبک‌تر…", "The network buffer ran dry; continuing at a lighter quality…"));
        return true;
    }

    private void SwitchVideo(PlaylistItem item, ResolvedMedia r, StreamChoice c, string message)
    {
        Log.Info($"quality: {QualityText(c)} ({c.FormatId}, {c.Codec}, {c.Kbps:0} kbit/s)");
        Osd?.Invoke(Controls.Glyphs.Quality, L.T("کیفیت تصویر: ", "Picture quality: ") + QualityText(c));
        r.VideoUrl = c.Url;
        r.VideoFormatId = c.FormatId;
        r.PlayingHeight = c.Height;
        r.PlayingHdr = c.Hdr;
        if (c.HasAudio) { r.AudioUrl = null; r.AudioFormatId = null; }
        else if (r.AudioUrl == null && (CurrentAudio(r) ?? r.AudioChoices.FirstOrDefault()) is { } a) { r.AudioUrl = a.Url; r.AudioFormatId = a.FormatId; }
        Reopen(item, message);
    }

    public void SetAudioChoice(string formatId)
    {
        var item = _current;
        if (Streams is not { } r || item == null || r.AudioChoices.FirstOrDefault(a => a.FormatId == formatId) is not { } c) return;
        if (CurrentAudio(r) == c) return;

        item.AudioLanguage = c.Language;
        Log.Info($"audio language: {c.Language} ({c.FormatId})");
        Osd?.Invoke(Controls.Glyphs.Speaker, L.T("زبان صدا: ", "Audio language: ") + LanguageText(c));
        if (r.AudioUrl == null) return; // sound inside the picture stream: nothing to swap
        r.AudioUrl = c.Url;
        r.AudioFormatId = c.FormatId;
        r.PlayingLanguage = c.Language;
        Reopen(item, L.T("تغییر زبان صدا…", "Changing audio language…"));
    }

    /// <summary>The viewer's pick for this item, applied whenever it is (re)opened.</summary>
    private static void ApplyAudioLanguage(PlaylistItem item, ResolvedMedia r)
    {
        if (item.AudioLanguage == null || r.AudioUrl == null) return;
        if (r.AudioChoices.FirstOrDefault(a => a.Language == item.AudioLanguage) is not { } c) return;
        r.AudioUrl = c.Url;
        r.AudioFormatId = c.FormatId;
        r.PlayingLanguage = c.Language;
    }

    private void Reopen(PlaylistItem item, string busyText)
    {
        // YouTube stream links are signed for about six hours: past four, ask yt-dlp again (MaxHeight
        // and AudioLanguage above make the new answer match the pick)
        if (DateTime.UtcNow - item.ResolvedAt > TimeSpan.FromHours(4))
        {
            Log.Info("quality: stream links are old, resolving again");
            item.Resolved = null;
        }
        _carryOver = new CarryOver(PersianOn, SubDelay, AudioDelay, Mpv.GetString("sid"));
        _reopenText = busyText;
        PlayItem(item, IsLive ? null : Math.Max(0, Position - 0.5));
    }

    /// <summary>OnFileLoaded after a switch: restore what a reopen resets. True when the Persian subtitles should restart as if the user asked.</summary>
    private bool RestoreCarryOver()
    {
        var c = _carryOver;
        _carryOver = null;
        if (c == null) return false;
        if (Math.Abs(c.SubDelay) > 0.001) SetSubDelay(c.SubDelay);
        if (Math.Abs(c.AudioDelay) > 0.001) Mpv.SetDouble("audio-delay", c.AudioDelay);
        if (c.Sid is { Length: > 0 } sid && sid != "auto") Mpv.SetString("sid", sid); // the same stream again: its subtitle choice stays (a new file starts on auto)
        // auto-start covers it when translation is on by default; otherwise the viewer had turned it on
        return c.PersianOn && !SettingsService.Current.TranslateEnabled;
    }

    // ------------------------------------------------------------ labels

    /// <summary>"1080p60", "2160p HDR · 4K".</summary>
    public static string QualityText(StreamChoice c) =>
        $"{c.Height}p" + (c.Fps >= 49 ? Math.Round(c.Fps).ToString(CultureInfo.InvariantCulture) : "") + (c.Hdr ? " HDR" : "") + (c.Premium ? " Premium" : "")
        + (c.Height >= 4320 ? " · 8K" : c.Height >= 2160 ? " · 4K" : c.Height >= 1440 ? " · 2K" : "");

    private static string ShortQuality(int height, bool hdr) =>
        (height >= 4320 ? "8K" : height >= 2160 ? "4K" : height + "p") + (hdr ? " HDR" : "");

    /// <summary>"حدود ۴۲۰ مگابایت در ساعت" — what an hour of this quality costs on a metered connection.</summary>
    private static string DataPerHour(double kbps)
    {
        if (kbps <= 0) return "";
        double mb = kbps * 3600 / 8 / 1000;
        return mb < 1000
            ? L.T("حدود ", "About ") + Fa.Num(Math.Round(mb / 10) * 10) + L.T(" مگابایت در ساعت", " MB per hour")
            : L.T("حدود ", "About ") + Fa.Num(mb / 1000, "0.#").Replace('.', L.En ? '.' : '٫') + L.T(" گیگابایت در ساعت", " GB per hour");
    }

    private static readonly Dictionary<string, string> LanguageNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["en"] = L.T("انگلیسی", "English"), ["es"] = L.T("اسپانیایی", "Spanish"), ["fr"] = L.T("فرانسوی", "French"), ["de"] = L.T("آلمانی", "German"), ["it"] = L.T("ایتالیایی", "Italian"), ["pt"] = L.T("پرتغالی", "Portuguese"),
        ["ru"] = L.T("روسی", "Russian"), ["uk"] = L.T("اوکراینی", "Ukrainian"), ["pl"] = L.T("لهستانی", "Polish"), ["nl"] = L.T("هلندی", "Dutch"), ["sv"] = L.T("سوئدی", "Swedish"), ["el"] = L.T("یونانی", "Greek"),
        ["tr"] = L.T("ترکی", "Turkish"), ["ar"] = L.T("عربی", "Arabic"), ["fa"] = L.T("فارسی", "Persian"), ["he"] = L.T("عبری", "Hebrew"), ["ur"] = L.T("اردو", "Urdu"), ["hi"] = L.T("هندی", "Hindi"), ["bn"] = L.T("بنگالی", "Bengali"),
        ["pa"] = L.T("پنجابی", "Punjabi"), ["mr"] = L.T("مراتی", "Marathi"), ["ta"] = L.T("تامیلی", "Tamil"), ["te"] = L.T("تلوگو", "Telugu"), ["ml"] = L.T("مالایالام", "Malayalam"), ["ja"] = L.T("ژاپنی", "Japanese"),
        ["ko"] = L.T("کره‌ای", "Korean"), ["zh"] = L.T("چینی", "Chinese"), ["zh-Hans"] = L.T("چینی (ساده)", "Chinese (Simplified)"), ["zh-Hant"] = L.T("چینی (سنتی)", "Chinese (Traditional)"), ["id"] = L.T("اندونزیایی", "Indonesian"),
        ["ms"] = L.T("مالایی", "Malay"), ["vi"] = L.T("ویتنامی", "Vietnamese"), ["th"] = L.T("تایلندی", "Thai"), ["fil"] = L.T("فیلیپینی", "Filipino"), ["ro"] = L.T("رومانیایی", "Romanian"), ["hu"] = L.T("مجاری", "Hungarian"), ["cs"] = L.T("چکی", "Czech"),
    };

    private static readonly Dictionary<string, string> RegionNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["US"] = L.T("آمریکا", "US"), ["GB"] = L.T("بریتانیا", "UK"), ["CA"] = L.T("کانادا", "Canada"), ["AU"] = L.T("استرالیا", "Australia"), ["IN"] = L.T("هند", "India"), ["BR"] = L.T("برزیل", "Brazil"),
        ["PT"] = L.T("پرتغال", "Portugal"), ["ES"] = L.T("اسپانیا", "Spain"), ["MX"] = L.T("مکزیک", "Mexico"), ["419"] = L.T("آمریکای لاتین", "Latin America"),
    };

    /// <summary>"انگلیسی (آمریکا) — اصلی", "اسپانیایی".</summary>
    public static string LanguageText(StreamChoice c)
    {
        string? name = null;
        if (c.Language is { Length: > 0 } lang)
        {
            if (LanguageNames.TryGetValue(lang, out var full)) name = full;
            else
            {
                var parts = lang.Split('-', 2);
                if (LanguageNames.TryGetValue(parts[0], out var baseName))
                    name = parts.Length > 1 && RegionNames.TryGetValue(parts[1], out var region) ? $"{baseName} ({region})" : baseName;
            }
        }
        name ??= c.LanguageName ?? c.Language ?? L.T("زبان نامشخص", "Unknown language");
        return c.IsOriginal ? name + L.T(" — اصلی", " — original") : name;
    }
}
