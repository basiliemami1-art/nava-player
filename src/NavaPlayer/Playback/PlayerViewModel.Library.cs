using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using NavaPlayer.Library;
using NavaPlayer.Services;

namespace NavaPlayer.Playback;

/// <summary>
/// What the playing file is: recognised from its name (see <see cref="MetadataService"/>), shown as
/// "Breaking Bad" + "فصل ۱ · قسمت ۱ — Pilot" instead of "Breaking.Bad.S01E01.720p.BluRay.x264".
/// </summary>
public sealed partial class PlayerViewModel
{
    private ParsedName? _parsed;
    private int _recognitionGen;

    /// <summary>The recognised movie/show, or null (not recognised / not a local file / still looking).</summary>
    [ObservableProperty] private MediaMeta? _mediaInfo;
    [ObservableProperty] private string _displayTitle = "";
    [ObservableProperty] private string _displaySubtitle = "";
    [ObservableProperty] private bool _isRecognizing;

    public ParsedName? Parsed => _parsed;

    /// <summary>Poster of the recognised title, else the history thumbnail (shown on the phone remote).</summary>
    public string? CurrentArtwork
    {
        get
        {
            if (MediaInfo?.PosterFile is { } p && File.Exists(p)) return p;
            if (_historyEntry?.Thumbnail is { } t && File.Exists(t)) return t;
            return null;
        }
    }
    public EpisodeMeta? CurrentEpisode => MediaInfo?.Episode(_parsed?.Season, _parsed?.Episode);
    public event Action? MediaInfoChanged;

    partial void OnTitleChanged(string value)
    {
        if (_parsed == null) DisplayTitle = value;
    }

    partial void OnMediaInfoChanged(MediaMeta? value)
    {
        OnPropertyChanged(nameof(CurrentEpisode));
        MediaInfoChanged?.Invoke();
        ApplyAnime4K(); // the show may now be known (its own choice) or recognised as animation
    }

    private void StartRecognition()
    {
        int gen = ++_recognitionGen;
        // local files and direct video links (a streamed file is named like the file it is); not YouTube
        _parsed = _current != null && _current.Kind != MediaKind.YouTube ? MetadataService.ParseFile(_current.NameHint ?? _current.Source) : null;
        OnPropertyChanged(nameof(FilmRestoreChoice));
        if (FilmRestoreChoice != "auto") ScheduleVsr(); // this show's restore choice
        MediaInfo = _parsed != null ? MetadataService.Peek(_parsed.Key) : null;
        UpdateDisplayTitle();
        ApplyAnime4K(); // this show's own choice (MediaInfo may not have changed)
        if (_parsed == null) return;
        if (_historyEntry != null) LibraryService.Attach(_historyEntry, _parsed, MediaInfo);
        _ = RecognizeAsync(_parsed, gen);
    }

    private async Task RecognizeAsync(ParsedName p, int gen, bool force = false)
    {
        IsRecognizing = MediaInfo == null;
        try
        {
            var m = await MetadataService.GetAsync(p, force);
            if (gen != _recognitionGen) return;
            if (m != null)
            {
                MediaInfo = m;
                UpdateDisplayTitle();
                if (_historyEntry != null) LibraryService.Attach(_historyEntry, p, m);
                if (m.IsSeries && p.Season is { } season)
                {
                    await MetadataService.EnsureSeasonAsync(m, season);
                    if (gen != _recognitionGen) return;
                    OnPropertyChanged(nameof(CurrentEpisode));
                    MediaInfoChanged?.Invoke();
                    UpdateDisplayTitle();
                }
            }
        }
        finally
        {
            if (gen == _recognitionGen) IsRecognizing = false;
        }
    }

    /// <summary>Fetch the current movie/show's details again (they are otherwise cached for a month).</summary>
    public void Rerecognize()
    {
        if (_parsed != null) _ = RecognizeAsync(_parsed, ++_recognitionGen, force: true);
    }

    /// <summary>Recognition settings changed (on/off, Persian titles, cache cleared).</summary>
    public void RefreshRecognition()
    {
        if (HasMedia) StartRecognition();
    }

    /// <summary>A correction made elsewhere (home page) may concern the file that is playing.</summary>
    public void OnRecognitionCorrected(string key)
    {
        if (_current == null || _parsed?.Key != key && MetadataService.ParseFile(_current.Source)?.Key != key) return;
        StartRecognition();
    }

    private void UpdateDisplayTitle()
    {
        var p = _parsed;
        var m = MediaInfo;
        if (p == null)
        {
            DisplayTitle = Title;
            DisplaySubtitle = "";
            return;
        }
        DisplayTitle = m?.DisplayTitle ?? p.Title;
        if (p.IsSeries)
        {
            var name = CurrentEpisode?.Name ?? p.EpisodeTitle;
            var label = LibraryService.EpisodeLabel(p.Season, p.Episode, p.EpisodeEnd);
            DisplaySubtitle = string.IsNullOrWhiteSpace(name) ? label : label + " — " + Fa.Ltr(name);
        }
        else
        {
            var year = m?.YearText ?? (p.Year is { } y ? Fa.Digits(y.ToString()) : null);
            var genres = m != null ? string.Join(L.T("، ", ", "), m.GenresFa.Take(2)) : null;
            DisplaySubtitle = Fa.Join(new[] { year, genres, m?.Runtime is { } r and > 0 ? Fa.Duration(r * 60) : null });
        }
    }
}
