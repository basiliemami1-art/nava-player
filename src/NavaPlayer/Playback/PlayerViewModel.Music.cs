using System.Collections.ObjectModel;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using NavaPlayer.Controls;
using NavaPlayer.Library;
using NavaPlayer.Services;

namespace NavaPlayer.Playback;

/// <summary>What is shown while music without a picture plays: singer, album, cover, and the lyrics that follow the song.</summary>
public sealed partial class PlayerViewModel
{
    public string MusicArtistAlbum { get; private set; } = "";
    public string? MusicCover { get; private set; }

    public ObservableCollection<LyricLineItem> MusicLyrics { get; } = new();

    [ObservableProperty] private bool _hasMusicLyrics;
    [ObservableProperty] private bool _musicLyricsSynced;
    [ObservableProperty] private bool _musicLyricsOn = SettingsService.Current.MusicLyricsOn;
    [ObservableProperty] private bool _musicLyricsBilingual = SettingsService.Current.MusicLyricsBilingual;
    /// <summary>Why there are no lyrics (yet), for the place where they would be; empty when there is nothing to say.</summary>
    [ObservableProperty] private string _musicLyricsStatus = "";

    private int _activeLyricIndex = -1;
    private CancellationTokenSource? _lyricsCts;
    private string? _lyricsArtist;

    public int ActiveLyricIndex => _activeLyricIndex;
    public event Action<int>? ActiveLyricChanged;

    public bool ShowMusicLyricsPanel => IsAudioOnly && MusicLyricsOn && HasMusicLyrics;

    /// <summary>A song whose lyrics can be shown, looked for or added (not a radio station).</summary>
    public bool CanHaveLyrics => HasMedia && IsAudioOnly && !IsLive && _current is { Channel: null };

    public bool HasOwnLyrics => CanHaveLyrics && _current != null && LyricsService.HasOwn(_current.Source);

    partial void OnMusicLyricsOnChanged(bool value)
    {
        SettingsService.Current.MusicLyricsOn = value;
        SettingsService.Save(notify: false);
        OnPropertyChanged(nameof(ShowMusicLyricsPanel));
    }

    partial void OnMusicLyricsBilingualChanged(bool value)
    {
        SettingsService.Current.MusicLyricsBilingual = value;
        SettingsService.Save(notify: false);
        if (value) _ = TranslateLyricsAsync();
    }

    partial void OnHasMusicLyricsChanged(bool value) => OnPropertyChanged(nameof(ShowMusicLyricsPanel));

    public void ToggleMusicLyrics()
    {
        MusicLyricsOn = !MusicLyricsOn;
        Osd?.Invoke(Glyphs.Lyrics, MusicLyricsOn
            ? HasMusicLyrics ? L.T("متن آهنگ روشن", "Lyrics on") : L.T("متن آهنگ روشن؛ برای این آهنگ متنی نیست", "Lyrics on. This song has none")
            : L.T("متن آهنگ خاموش", "Lyrics off"));
    }

    /// <summary>The user allows (or stops) asking lrclib.net; a song without lyrics is looked up at once.</summary>
    public void SetOnlineLyrics(bool on)
    {
        SettingsService.Current.OnlineLyrics = on;
        SettingsService.Save();
        if (on && CanHaveLyrics && !HasMusicLyrics && _current is { } item) _ = FindLyricsAsync(item, onlineOnly: true);
    }

    /// <summary>The user allows (or stops) sending lyrics to the translators.</summary>
    public void SetTranslateLyrics(bool on)
    {
        SettingsService.Current.TranslateLyrics = on;
        SettingsService.Save();
        if (!on) return;
        if (!MusicLyricsBilingual) MusicLyricsBilingual = true; // starts the translation too
        else _ = TranslateLyricsAsync();
    }

    public void SeekLyric(LyricLineItem? line)
    {
        if (line is { IsSynced: true } && HasMedia && Duration > 0) Seek(line.Time);
    }

    /// <summary>
    /// Lyrics from a file the user dropped or chose. Nava keeps its own copy for this song; the file, and any .lrc already
    /// beside the song, stay untouched.
    /// </summary>
    public async Task ImportLyricsFileAsync(string file)
    {
        if (_current is not { } item || !CanHaveLyrics) return;
        try
        {
            if (await Task.Run(() => LyricsService.Import(item.Source, file)) is not { } parsed)
            {
                Osd?.Invoke(Glyphs.Warning, L.T("در این فایل متن آهنگ پیدا نشد", "There are no lyrics in this file"));
                return;
            }
            if (_current != item) return;
            if (!MusicLyricsOn) MusicLyricsOn = true;
            ShowLyrics(parsed);
            Osd?.Invoke(Glyphs.Lyrics, L.T("متن آهنگ اضافه شد", "Lyrics added"));
        }
        catch (Exception ex)
        {
            Log.Warn("lyrics file: " + ex.GetType().Name);
            Osd?.Invoke(Glyphs.Warning, L.T("این فایل خوانده نشد", "This file couldn't be read"));
        }
    }

    public void RemoveOwnLyrics()
    {
        if (_current is not { } item) return;
        try { LyricsService.RemoveOwn(item.Source); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("lyrics not removed: " + ex.GetType().Name); return; }
        ClearLyrics();
        _ = FindLyricsAsync(item);
    }

    private void ClearLyrics()
    {
        _lyricsCts?.Cancel();
        MusicLyrics.Clear();
        _activeLyricIndex = -1;
        HasMusicLyrics = false;
        MusicLyricsSynced = false;
        MusicLyricsStatus = "";
        ActiveLyricChanged?.Invoke(-1);
    }

    private async void UpdateMusicPresentation()
    {
        ClearLyrics();
        _lyricsArtist = null;
        var item = _current;
        MusicArtistAlbum = "";
        MusicCover = null;
        void Notify()
        {
            OnPropertyChanged(nameof(MusicArtistAlbum));
            OnPropertyChanged(nameof(MusicCover));
            OnPropertyChanged(nameof(ShowMusicLyricsPanel));
            OnPropertyChanged(nameof(CanHaveLyrics));
        }
        Notify();
        if (item == null || !IsAudioOnly) return;
        try
        {
            string artist, album;
            if (item.Kind == MediaKind.File)
            {
                string source = item.Source;
                var entry = MediaCatalog.Entries.FirstOrDefault(e => e.Path.Equals(source, StringComparison.OrdinalIgnoreCase))
                    ?? await Task.Run(() =>
                    {
                        // the full path, not the name: "01.mp3" of two albums must not share a cover
                        var probe = new CatalogEntry { Path = source, Title = Path.GetFileNameWithoutExtension(source), Audio = true, Fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source))) };
                        MusicTagReader.Read(probe);
                        return probe;
                    });
                if (_current != item) return;
                if (entry.Title.Length > 0) Title = entry.Title;
                (artist, album) = (entry.Artist, entry.Album);
                MusicCover = entry.Cover != null && File.Exists(entry.Cover) ? entry.Cover : null;
            }
            else
            {
                artist = Mpv.GetString("metadata/by-key/artist") ?? "";
                album = Mpv.GetString("metadata/by-key/album") ?? "";
                MusicCover = item.Thumbnail;
            }
            _lyricsArtist = artist;
            MusicArtistAlbum = string.Join(L.Sep, new[] { artist, album }.Where(v => v.Length > 0));
            Notify();
        }
        catch (Exception ex)
        {
            Log.Info("music tags: " + ex.GetType().Name); // a damaged tag costs the cover, not the song
            if (_current != item) return;
        }
        await FindLyricsAsync(item);
    }

    private async Task FindLyricsAsync(PlaylistItem item, bool onlineOnly = false)
    {
        if (!CanHaveLyrics) return;
        _lyricsCts?.Cancel();
        var cts = _lyricsCts = new CancellationTokenSource();
        bool Here() => !cts.IsCancellationRequested && _current == item;
        try
        {
            var found = onlineOnly ? null : await LyricsService.FindLocalAsync(item.Source, cts.Token);
            if (!Here()) return;
            if (found == null && SettingsService.Current.OnlineLyrics)
            {
                MusicLyricsStatus = L.T("در حال جستجوی متن آهنگ…", "Looking for the lyrics…");
                found = await LyricsService.FindOnlineAsync(item.Source, Title, _lyricsArtist, Duration, cts.Token);
                if (!Here()) return;
            }
            if (found != null) ShowLyrics(found);
            else MusicLyricsStatus = SettingsService.Current.OnlineLyrics ? L.T("متن این آهنگ پیدا نشد", "No lyrics found for this song") : L.T("متن این آهنگ همراهش نیست", "This song comes without lyrics");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Log.Info("lyrics: " + ex.GetType().Name);
            if (Here()) MusicLyricsStatus = L.T("جستجوی متن آهنگ انجام نشد؛ اینترنت را بررسی کنید", "The lyrics search didn't work. Check the internet connection");
        }
    }

    private void ShowLyrics(ParsedLyrics parsed)
    {
        ClearLyrics();
        _lyricsCts = new CancellationTokenSource();
        foreach (var l in parsed.Lines) MusicLyrics.Add(l);
        MusicLyricsSynced = parsed.IsSynced;
        HasMusicLyrics = MusicLyrics.Count > 0;
        UpdateLyricsForTime(Position);
        _ = TranslateLyricsAsync();
    }

    private async Task TranslateLyricsAsync()
    {
        if (_lyricsCts is not { } cts || MusicLyrics.Count == 0 || !MusicLyricsBilingual) return;
        try { await LyricsService.TranslateAsync(MusicLyrics.ToList(), Title, cts.Token); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Log.Info("lyrics translation: " + ex.GetType().Name); }
    }

    private void UpdateLyricsForTime(double t)
    {
        if (!IsAudioOnly || !HasMusicLyrics || !MusicLyricsSynced || MusicLyrics.Count == 0) return;
        int idx = LyricsService.ActiveIndexAt(MusicLyrics, t);
        if (idx == _activeLyricIndex) return;
        if (_activeLyricIndex >= 0 && _activeLyricIndex < MusicLyrics.Count) MusicLyrics[_activeLyricIndex].IsActive = false;
        _activeLyricIndex = idx;
        if (idx >= 0) MusicLyrics[idx].IsActive = true;
        ActiveLyricChanged?.Invoke(idx);
    }
}
