using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using NavaPlayer.Services;

namespace NavaPlayer.Playback;

public enum MediaKind { File, Url, YouTube }

/// <summary>Equalizer gain label: +۳ / −۲ / ۰.</summary>
public sealed class SignedFaConverter : System.Windows.Data.IValueConverter
{
    public static readonly SignedFaConverter Instance = new();
    public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
    {
        double v = value is double d ? Math.Round(d) : 0;
        return (v > 0 ? "+" : v < 0 ? "−" : "") + Fa.Num(Math.Abs(v));
    }
    public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) =>
        System.Windows.Data.Binding.DoNothing;
}

public sealed class FaDigitsConverter : System.Windows.Data.IValueConverter
{
    public static readonly FaDigitsConverter Instance = new();
    public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) =>
        Fa.Digits(System.Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? "");
    public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) =>
        System.Windows.Data.Binding.DoNothing;
}

public sealed partial class PlaylistItem : ObservableObject
{
    public string Source { get; init; } = "";
    public MediaKind Kind { get; init; }
    [ObservableProperty] private string _title = "";
    [ObservableProperty] private double _duration;
    [ObservableProperty] private bool _isCurrent;
    [ObservableProperty] private string? _thumbnail;
    public ResolvedMedia? Resolved { get; set; }
    public DateTime ResolvedAt { get; set; }
    public int? MaxHeight { get; set; }
    /// <summary>AV1 stuttered or broke on this item: it is asked for in VP9/H.264 instead.</summary>
    public bool AvoidAv1 { get; set; }
    /// <summary>Audio language the viewer picked for this item (YouTube dubbed tracks); kept across reconnects and re-resolves.</summary>
    public string? AudioLanguage { get; set; }
    /// <summary>Subtitle files the viewer opened with this item; selected again on every (re)open and kept in the saved queue.</summary>
    public List<string> AttachedSubtitles { get; } = new();
    /// <summary>Dub sound in separate files the viewer put on this item; attached again on every (re)open.</summary>
    public List<string> DubFiles { get; } = new();
    /// <summary>The dub file that was playing (selected again after a quality switch or reconnect), or null for the item's own sound.</summary>
    public string? ActiveDub { get; set; }
    /// <summary>The audio-delay that syncs the dub with the picture (kept while the item's own sound plays without it).</summary>
    public double DubDelay { get; set; }
    /// <summary>The folder was already searched for dub files lying next to this video.</summary>
    public bool DubScanned { get; set; }
    internal string? OnlineSearchLanguage { get; set; }
    /// <summary>A live TV channel (no history, no recognition; zapping goes through the playlist).</summary>
    public IptvChannel? Channel { get; set; }
    /// <summary>The name to recognise the video by when its address says nothing ("…/movie/u/p/500.mkv" of an IPTV service).</summary>
    public string? NameHint { get; set; }
    /// <summary>Custom HTTP headers (e.g. WebDAV Basic Auth or Jellyfin X-Emby-Token) passed directly to libmpv.</summary>
    public Dictionary<string, string>? Headers { get; set; }
    /// <summary>Where the file of a server item really lies when that is another host; opened without <see cref="Headers"/>.</summary>
    public string? RedirectedUrl { get; set; }
    /// <summary>Subtitles waiting on the server for the moment this item is opened.</summary>
    public List<ServerSubtitle>? ServerSubtitles { get; set; }
    /// <summary>The address of the picture and sound for a second reader (clips, recording, speech), with what it must send.</summary>
    public (string Url, IReadOnlyDictionary<string, string>? Headers) Readable =>
        Resolved is { VideoUrl.Length: > 0 } r ? (r.VideoUrl, r.Headers) : RedirectedUrl is { } moved ? (moved, null) : (Source, Headers);
    /// <summary>Direct media stream (WebDAV / Jellyfin): bypass yt-dlp page scraping even when the URL has no file extension.</summary>
    public bool DirectStream { get; set; }
    private readonly Dictionary<string, string> _subtitleFiles = new();
    public string? OnlineSubFile
    {
        get => _subtitleFiles.GetValueOrDefault(TargetLanguage.Code);
        set
        {
            if (value == null) _subtitleFiles.Remove(TargetLanguage.Code);
            else _subtitleFiles[TargetLanguage.Code] = value;
        }
    }

    /// <summary>Second line in the playlist: what is on for a channel, else the length.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(SecondLine))] private string? _detail;
    public string SecondLine => Detail ?? DurationText;
    public string ChannelNumber => Channel != null ? Fa.Digits(Channel.Number.ToString()) : "";
    public string KindGlyph => Channel != null ? "" : Kind switch { MediaKind.YouTube => "\uE768", MediaKind.Url => "\uE774", _ => PlayerViewModel.IsAudioFile(Source) ? "\uE8D6" : "\uE714" };
    public string DurationText => Duration > 0 ? Fa.Time(Duration) : "";
    partial void OnDurationChanged(double value) { OnPropertyChanged(nameof(DurationText)); OnPropertyChanged(nameof(SecondLine)); }

    public static PlaylistItem FromPath(string path) => new()
    {
        Source = path,
        Kind = MediaKind.File,
        Title = Path.GetFileNameWithoutExtension(path),
    };

    public static PlaylistItem FromUrl(string url, string? title = null, double duration = 0) => new()
    {
        Source = url,
        Kind = YouTubeUrl.IsYouTube(url) ? MediaKind.YouTube : MediaKind.Url,
        Title = title ?? ShortUrl(url),
        Duration = duration,
    };

    private static string ShortUrl(string url)
    {
        try
        {
            var u = new Uri(url);
            var name = Path.GetFileName(u.AbsolutePath);
            return string.IsNullOrEmpty(name) ? u.Host : Uri.UnescapeDataString(name);
        }
        catch { return url; }
    }
}

public sealed class TrackItem
{
    public long Id { get; init; }
    public string Type { get; init; } = "";
    public string? Title { get; init; }
    public string? Lang { get; init; }
    public string? Codec { get; init; }
    /// <summary>"Main 10", "High"…</summary>
    public string? Profile { get; init; }
    public bool IsExternal { get; init; }
    public string? ExternalFile { get; init; }
    public int? FfIndex { get; init; }
    /// <summary>Demuxer track id (the Matroska TrackNumber for MKV files).</summary>
    public int? SrcId { get; init; }
    public bool IsDefault { get; init; }
    public bool IsForced { get; init; }
    public bool IsSelected { get; set; }
    public int? Width { get; init; }
    public int? Height { get; init; }
    public long HlsRate { get; init; }
    public int[] Programs { get; init; } = [];
    public int? Channels { get; init; }

    public bool IsImageSub => Codec is "hdmv_pgs_subtitle" or "dvd_subtitle" or "dvb_subtitle" or "xsub" or "pgssub" or "dvdsub";
    public bool IsText => Type == "sub" && !IsImageSub;

    /// <summary>The track is already in the language smart subtitles translate into (Persian by default; see
    /// <see cref="Services.TargetLanguage"/>), so it needs no translation.</summary>
    public bool IsPersian
    {
        get
        {
            var target = Services.TargetLanguage.Current;
            if (Services.TargetLanguage.Matches(target, Lang)) return true;
            if (Services.TargetLanguage.FromTag(Lang) != null) return false;
            var t = (Title ?? "").ToLowerInvariant();
            if (target.Code == "fa") return t.Contains("persian") || t.Contains("farsi") || t.Contains("فارسی");
            // a title such as "English (SDH)" or "Español" names the language
            var first = target.Name.Split(' ', '(')[0].ToLowerInvariant();
            return (first.Length > 3 && t.Contains(first)) || t.Contains(target.Native.ToLowerInvariant());
        }
    }

    public bool IsEnglish
    {
        get
        {
            var l = (Lang ?? "").ToLowerInvariant();
            return l is "en" or "eng" or "en-us" or "en-gb" || (Title ?? "").Contains("English", StringComparison.OrdinalIgnoreCase);
        }
    }

    public string Display
    {
        get
        {
            var parts = new List<string>();
            var lang = LanguageName(Lang);
            if (!string.IsNullOrWhiteSpace(Title)) parts.Add(Title!);
            if (lang != null && (Title == null || !Title.Contains(lang, StringComparison.OrdinalIgnoreCase))) parts.Add(lang);
            if (parts.Count == 0) parts.Add(Type == "audio" ? L.T("صدای ", "Audio ") + Fa.Digits(Id.ToString()) : L.T("ترک ", "Track ") + Fa.Digits(Id.ToString()));
            var extra = new List<string>();
            if (!string.IsNullOrEmpty(Codec)) extra.Add(CodecName(Codec!));
            if (Channels is > 0) extra.Add(Channels switch { 1 => L.T("مونو", "mono"), 2 => L.T("استریو", "stereo"), 6 => "5.1", 8 => "7.1", _ => Channels + "ch" });
            if (IsExternal) extra.Add(L.T("فایل جدا", "separate file"));
            if (IsForced) extra.Add(L.T("اجباری", "forced"));
            return Fa.Join(parts) + (extra.Count > 0 ? (L.En ? "  (" + string.Join(", ", extra) + ")" : "\u200F  (" + string.Join("، ", extra) + ")\u200F") : "");
        }
    }

    public static string? LanguageName(string? code) => (code ?? "").ToLowerInvariant() switch
    {
        "" => null,
        "fa" or "fas" or "per" or "fa-ir" => L.T("فارسی", "Persian"),
        "en" or "eng" or "en-us" or "en-gb" => L.T("انگلیسی", "English"),
        "ar" or "ara" => L.T("عربی", "Arabic"),
        "de" or "ger" or "deu" => L.T("آلمانی", "German"),
        "fr" or "fre" or "fra" => L.T("فرانسوی", "French"),
        "es" or "spa" => L.T("اسپانیایی", "Spanish"),
        "it" or "ita" => L.T("ایتالیایی", "Italian"),
        "ru" or "rus" => L.T("روسی", "Russian"),
        "tr" or "tur" => L.T("ترکی", "Turkish"),
        "ja" or "jpn" => L.T("ژاپنی", "Japanese"),
        "ko" or "kor" => L.T("کره‌ای", "Korean"),
        "zh" or "chi" or "zho" => L.T("چینی", "Chinese"),
        "hi" or "hin" => L.T("هندی", "Hindi"),
        "pt" or "por" => L.T("پرتغالی", "Portuguese"),
        "und" => null,
        var c => c,
    };

    private static string CodecName(string c) => c switch
    {
        "subrip" => "SRT",
        "ass" or "ssa" => "ASS",
        "webvtt" => "VTT",
        "mov_text" => "MP4 Text",
        "hdmv_pgs_subtitle" => L.T("PGS (تصویری)", "PGS (image)"),
        "dvd_subtitle" => L.T("VobSub (تصویری)", "VobSub (image)"),
        "aac" => "AAC", "ac3" => "AC3", "eac3" => "E-AC3", "dts" => "DTS", "truehd" => "TrueHD",
        "flac" => "FLAC", "opus" => "Opus", "mp3" => "MP3", "vorbis" => "Vorbis",
        "h264" => "H.264", "hevc" => "HEVC", "av1" => "AV1", "vp9" => "VP9",
        _ => c.ToUpperInvariant(),
    };
}

public sealed class ChapterItem
{
    public int Index { get; init; }
    public double Time { get; init; }
    public string Title { get; init; } = "";
    public string TimeText => Fa.Time(Time);
}

public sealed class EqBand : ObservableObject
{
    private double _gain;
    public int Index { get; init; }
    public double Frequency { get; init; }
    public string Label => Frequency >= 1000 ? Fa.Num(Frequency / 1000, "0.#") + "k" : Fa.Num(Frequency);
    public double Gain
    {
        get => _gain;
        set => SetProperty(ref _gain, Math.Round(value, 1));
    }
}
