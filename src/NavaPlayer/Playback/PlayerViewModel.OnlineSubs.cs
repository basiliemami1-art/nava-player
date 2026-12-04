using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using NavaPlayer.Library;
using NavaPlayer.Services;
using NavaPlayer.Subtitles;

namespace NavaPlayer.Playback;

/// <summary>
/// Persian subtitles from the internet: when a film or episode has none, the best match is found
/// (exact file by hash, else the release closest to the video's name), downloaded, aligned to the
/// speech in the film's sound and shown — human subtitles instead of a machine translation. Local
/// files get the subtitle saved next to them; links keep it in Nava's data folder and the history.
/// </summary>
public sealed partial class PlayerViewModel
{
    [ObservableProperty] private string _onlineSubState = "";
    [ObservableProperty] private bool _onlineSubBusy;

    private CancellationTokenSource? _onlineSubCts;

    /// <summary>A short message on the video (for views that have no OSD of their own).</summary>
    public void ShowMessage(string glyph, string text) => Osd?.Invoke(glyph, text);

    /// <summary>What is known about the playing video, for a subtitle search (no hash yet).</summary>
    public SubtitleQuery? CurrentSubtitleQuery()
    {
        var item = _current;
        if (item == null || item.Kind == MediaKind.YouTube) return null;
        var p = _parsed ?? MetadataService.ParseFile(item.NameHint ?? item.Source);
        var meta = MediaInfo;
        string release = item.NameHint != null ? Path.GetFileNameWithoutExtension(item.NameHint)
            : MetadataService.NamePath(item.Source) is { } path ? Path.GetFileNameWithoutExtension(path) : Title;
        var name = meta?.Title is { Length: > 1 } t ? t : p?.Title ?? Title;
        // "NightOfTheLivingDead" (a name without separators) → "Night Of The Living Dead"
        if (!name.Contains(' ') && name.Length > 8)
            name = System.Text.RegularExpressions.Regex.Replace(name, @"(?<=[a-z])(?=[A-Z])|(?<=[A-Za-z])(?=\d{4})", " ");
        return new SubtitleQuery
        {
            Title = name,
            Year = meta?.Year ?? p?.Year,
            Season = p?.Season,
            Episode = p?.Episode,
            ImdbId = meta?.ImdbId,
            ReleaseName = release,
            Fps = Mpv.GetDouble("container-fps") ?? 0,
        };
    }

    /// <summary>On every file: a film or episode with no Persian subtitle gets one looked up, once.</summary>
    private void MaybeFetchOnlineSubtitles()
    {
        var item = _current;
        if (item == null || item.OnlineSubsTried || !SettingsService.Current.OnlineSubtitles) return;
        if (item.Kind == MediaKind.YouTube || IsAudioOnly || IsLive) return;
        item.OnlineSubsTried = true;
        _ = AutoFetchAsync(item);
    }

    private async Task AutoFetchAsync(PlaylistItem item)
    {
        // let recognition settle (its IMDb id finds subtitles by id) and external subtitles load
        await Task.Delay(TimeSpan.FromSeconds(4));
        if (_current != item || !HasMedia) return;
        if (Duration is > 0 and < 600) return; // clips and trailers
        if (SubtitleTracks.Any(t => t.IsPersian)) { Log.Info("subtitles: the video has Persian subtitles; no online search"); return; }
        var q = CurrentSubtitleQuery();
        if (q == null || (q.Title.Length < 2 && q.ImdbId == null)) return;

        var cts = NewOnlineSubCts();
        OnlineSubBusy = true;
        OnlineSubState = L.T("جستجوی زیرنویس فارسی در اینترنت…", "Searching online for subtitles in your language…");
        try
        {
            if (await SubtitleSearch.HashAsync(item.Source, cts.Token) is { } h) q = q with { FileHash = h.Hash, FileSize = h.Size };
            var found = await SubtitleSearch.SearchAsync(q, cts.Token);
            if (_current != item) return;
            if (found.Count == 0)
            {
                OnlineSubState = L.T("زیرنویس فارسی در اینترنت پیدا نشد", "No subtitles in your language were found online");
                return;
            }
            var (best, text) = await PickByContentAsync(found, q, cts.Token);
            if (_current != item) return;
            if (best == null)
            {
                OnlineSubState = L.T("زیرنویس‌های پیدا‌شده با این فیلم جور نبودند (خراب، ناقص یا برای نسخهٔ دیگری)", "The subtitles found didn't match this film (broken, incomplete or for another release)");
                return;
            }
            await ApplyOnlineSubtitleAsync(best, q, sync: SettingsService.Current.AutoSyncSubtitles && item.Kind == MediaKind.File, auto: true, cts.Token, text);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Log.Info("subtitles: online search failed: " + ex.Message);
            if (_current == item) OnlineSubState = L.T("جستجوی زیرنویس انجام نشد (اینترنت را بررسی کنید)", "The subtitle search failed (check the internet)");
        }
        finally
        {
            if (_current == item) OnlineSubBusy = false;
        }
    }

    private CancellationTokenSource NewOnlineSubCts()
    {
        _onlineSubCts?.Cancel();
        return _onlineSubCts = new CancellationTokenSource();
    }

    /// <summary>The search behind the subtitle dialog (the hash is added here).</summary>
    public async Task<List<SubtitleCandidate>> SearchOnlineSubtitlesAsync(SubtitleQuery q, CancellationToken ct)
    {
        var item = _current;
        if (item != null && q.FileHash == null && await SubtitleSearch.HashAsync(item.Source, ct) is { } h)
            q = q with { FileHash = h.Hash, FileSize = h.Size };
        return await SubtitleSearch.SearchAsync(q, ct);
    }

    /// <summary>Downloads a subtitle, aligns it to the speech if asked, saves it and shows it.</summary>
    public async Task<string> ApplyOnlineSubtitleAsync(SubtitleCandidate c, SubtitleQuery q, bool sync, bool auto, CancellationToken ct,
        (string Text, string Ext)? downloaded = null)
    {
        var item = _current ?? throw new InvalidOperationException("nothing is playing");
        OnlineSubBusy = true;
        OnlineSubState = L.T("دریافت زیرنویس از ", "Downloading subtitles from ") + c.Source + "…";
        try
        {
            var (text, ext) = downloaded ?? await SubtitleSearch.DownloadAsync(c, q, ct);
            var cues = SubtitleParser.Parse(text, ext);
            string syncNote = c.HashMatch ? L.T(" · ساخته‌شده برای همین فایل", " · made for this exact file") : "";
            if (sync && !c.HashMatch)
            {
                OnlineSubState = L.T("هم‌زمان‌سازی با صدای فیلم…", "Syncing to the film's audio…");
                var r = await AlignToSpeechAsync(item, cues, ct);
                if (r is { Confident: true, IsChange: true })
                {
                    cues = SubtitleAligner.Apply(cues, r);
                    text = SubtitleParser.ToSrt(cues);
                    ext = ".srt";
                    syncNote = " · " + DescribeShift(r);
                }
                else if (r is { Confident: true }) syncNote = L.T(" · زمان‌بندی از قبل درست بود", " · the timing was already right");
                else syncNote = L.T(" · هم‌زمان‌سازی خودکار مطمئن نبود؛ در صورت نیاز با Z و X تنظیم کنید", " · automatic sync wasn't sure; adjust with Z and X if needed");
            }
            if (_current != item) return "";
            var file = SaveOnlineSubtitle(item, text, ext, c.Source);
            AttachOnlineSubtitle(item, file, c.Source);
            var msg = L.T("زیرنویس فارسی از ", "Subtitles from ") + c.Source + syncNote;
            OnlineSubState = msg;
            Log.Info($"subtitles: applied {c.Source} '{c.Release}' (score {c.Score:0}, hash {c.HashMatch}) -> {file}");
            Osd?.Invoke("", auto ? L.T("زیرنویس فارسی از اینترنت پیدا شد", "Subtitles in your language found online") + syncNote : msg);
            return msg;
        }
        finally
        {
            if (_current == item) OnlineSubBusy = false;
        }
    }

    /// <summary>
    /// The search ranks by name, hash and downloads; the top few are also read before one is chosen: a file
    /// that is not Persian, is garbled (wrong code page), is cut short or belongs to a longer or shorter cut of
    /// the film loses to one that fits. An exact hash match is trusted as it is.
    /// </summary>
    private async Task<(SubtitleCandidate? Best, (string Text, string Ext)? Downloaded)> PickByContentAsync(
        List<SubtitleCandidate> found, SubtitleQuery q, CancellationToken ct)
    {
        if (found[0].HashMatch) return (found[0], null);
        SubtitleCandidate? best = null;
        (string, string)? bestText = null;
        double bestScore = double.MinValue;
        foreach (var c in found.Take(3))
        {
            ct.ThrowIfCancellationRequested();
            OnlineSubState = L.T("بررسی زیرنویس‌های پیدا‌شده…", "Checking the subtitles found…");
            try
            {
                var (text, ext) = await SubtitleSearch.DownloadAsync(c, q, ct);
                var (fit, why) = ContentFit(SubtitleParser.Parse(text, ext), text);
                Log.Info($"subtitles: candidate {c.Source} '{c.Release}' score {c.Score:0} fit {fit:0} ({why})");
                if (fit <= -1000) continue;
                double total = c.Score + fit;
                if (total > bestScore) { bestScore = total; best = c; bestText = (text, ext); }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { Log.Info($"subtitles: candidate {c.Source} failed: {ex.Message}"); }
        }
        return (best, bestText);
    }

    /// <summary>How well a downloaded subtitle fits the film (−1000: unusable).</summary>
    private (double Fit, string Why) ContentFit(List<SubtitleCue> cues, string raw)
    {
        if (cues.Count < 20) return (-1000, "too few lines");
        int letters = 0, persian = 0;
        foreach (var ch in raw)
        {
            if (!char.IsLetter(ch)) continue;
            letters++;
            if (ch is >= '\u0600' and <= '\u06FF' or >= '\uFB50' and <= '\uFEFF') persian++;
        }
        double faShare = letters == 0 ? 0 : (double)persian / letters;
        int garbled = raw.Count(ch => ch is '\uFFFD' or 'Ø' or 'Ù' or 'Ú' or 'Û' or 'Ã');
        if (faShare < 0.5) return (-1000, $"not Persian ({faShare:P0})");
        if (garbled > Math.Max(20, raw.Length / 200)) return (-1000, $"garbled ({garbled})");
        double fit = 0;
        var why = new List<string> { $"fa {faShare:P0}" };
        if (Duration > 600)
        {
            double last = cues.Max(c => c.End), first = cues.Min(c => c.Start);
            double cover = last / Duration;
            why.Add($"covers {cover:P0}");
            // 23.976 vs 25 fps differ by 4%: alignment fixes that; much more is another cut (or a part of the film)
            if (cover < 0.7 || cover > 1.12) fit -= 150;
            else if (cover < 0.85 || cover > 1.06) fit -= 40;
            else fit += 30;
            if (first > Duration * 0.2) fit -= 60;
            double perMinute = cues.Count / (Duration / 60);
            if (perMinute < 2) { fit -= 25; why.Add("sparse"); }
        }
        return (fit, string.Join(", ", why));
    }

    /// <summary>Reads the film's speech and finds where the subtitle belongs.</summary>
    private async Task<AlignResult?> AlignToSpeechAsync(PlaylistItem item, List<SubtitleCue> cues, CancellationToken ct)
    {
        string source = item.Resolved?.VideoUrl is { Length: > 0 } v && item.Resolved.AudioUrl == null ? v
            : item.Resolved?.AudioUrl ?? item.Source;
        bool local = item.Kind == MediaKind.File;
        // a local file is read whole (up to 50 min, enough for offset and stretch); a link only a few
        // minutes from the 5th, so as not to download the film a second time
        double length = local ? 3000 : 240;
        double start = local ? 0 : SubtitleAligner.DensestWindow(cues, length, Duration);
        var speech = await SpeechScanner.ScanAsync(source, start, length, item.Resolved?.Headers, ct);
        if (speech == null) return null;
        if (SpeechScanner.Diagnostics)
        {
            File.WriteAllLines(Path.Combine(AppPaths.CacheDir, "subsync-db.txt"),
                speech.Speech.Select(d => d.ToString("0.0", CultureInfo.InvariantCulture)).Prepend(speech.Start.ToString(CultureInfo.InvariantCulture)));
            File.WriteAllText(Path.Combine(AppPaths.CacheDir, "subsync-cues.srt"), SubtitleParser.ToSrt(cues), new UTF8Encoding(false));
        }
        return await Task.Run(() => SubtitleAligner.Align(cues, speech), ct);
    }

    private static string DescribeShift(AlignResult r)
    {
        var parts = new List<string>();
        if (Math.Abs(r.Offset) >= 0.12)
            parts.Add(Fa.Num(Math.Abs(r.Offset), "0.0").Replace('.', L.En ? '.' : '٫') + L.T(" ثانیه ", " s ") + (r.Offset > 0 ? L.T("عقب‌تر", "later") : L.T("جلوتر", "earlier")) + L.T(" برده شد", " shifted"));
        if (Math.Abs(r.Ratio - 1) > 1e-6) parts.Add(L.T("نرخ فریم اصلاح شد", "frame rate corrected"));
        return L.T("هم‌زمان‌شده (", "Synced (") + string.Join(L.T("، ", ", "), parts) + ")";
    }

    /// <summary>
    /// Next to a local video as "Name.opensubtitles.fa.srt" (mpv loads it by itself next time),
    /// else — a link, or a folder we cannot write to — in Nava's data folder.
    /// </summary>
    private static string SaveOnlineSubtitle(PlaylistItem item, string text, string ext, string source)
    {
        var tag = "." + source.ToLowerInvariant() + ".fa" + ext;
        if (item.Kind == MediaKind.File)
        {
            try
            {
                var path = Path.Combine(Path.GetDirectoryName(item.Source)!, Path.GetFileNameWithoutExtension(item.Source) + tag);
                File.WriteAllText(path, text, new UTF8Encoding(true));
                return path;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Info("subtitles: cannot write beside the video: " + ex.Message); }
        }
        var dir = Path.Combine(AppPaths.DataDir, "subtitles");
        Directory.CreateDirectory(dir);
        var key = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(HistoryService.MediaIdentity(item.Source) ?? HistoryService.KeyFor(item.Source))))[..16].ToLowerInvariant();
        var file = Path.Combine(dir, key + tag);
        File.WriteAllText(file, text, new UTF8Encoding(true));
        return file;
    }

    /// <summary>Shows a subtitle file as the Persian track (instead of a machine translation) and remembers it.</summary>
    private void AttachOnlineSubtitle(PlaylistItem item, string file, string source)
    {
        foreach (var t in SubtitleTracks.Where(t => t.IsExternal && string.Equals(t.ExternalFile, file, StringComparison.OrdinalIgnoreCase)).ToList())
            Mpv.Command("sub-remove", t.Id.ToString(CultureInfo.InvariantCulture)); // a new version of the same file
        if (PersianOn) StopPersian(); // a person's translation beats the machine's
        Mpv.Command("sub-add", file, "select", L.T("فارسی · ", "Subtitles · ") + source, "fa");
        Mpv.SetFlag("sub-visibility", true);
        PersianStatus = L.T("زیرنویس فارسی از ", "Subtitles from ") + source + L.T(" نمایش داده می‌شود", " are shown");
        item.OnlineSubFile = file;
        if (_historyEntry != null)
        {
            _historyEntry.SubtitleFiles = new List<string> { file };
            HistoryService.Save();
        }
    }

    /// <summary>On every (re)open: a subtitle found earlier for this video comes back (links have no file beside them).</summary>
    private void OnFileLoadedOnlineSubs()
    {
        var item = _current;
        if (item == null) return;
        var edited = EditedSubtitlePath(item.Source);
        var file = File.Exists(edited) ? edited : item.OnlineSubFile ?? _historyEntry?.SubtitleFiles?.FirstOrDefault();
        if (file == null || !File.Exists(file)) return;
        item.OnlineSubFile = file;
        item.OnlineSubsTried = true;
        if (SubtitleTracks.Any(t => t.IsExternal && string.Equals(t.ExternalFile, file, StringComparison.OrdinalIgnoreCase))) return; // mpv found it beside the video
        Mpv.Command("sub-add", file, "select", L.T("فارسی · ", "Subtitles · ") + SourceOf(file), "fa");
        Log.Info("subtitles: re-attached " + Path.GetFileName(file));
    }

    private static string SourceOf(string file) =>
        file.Contains(".subdl.", StringComparison.OrdinalIgnoreCase) ? "SubDL" : file.Contains(".opensubtitles.", StringComparison.OrdinalIgnoreCase) ? "OpenSubtitles" : L.T("اینترنت", "the internet");

    /// <summary>Test hook: "title|year|sync" — searches like the dialog and applies the best result.</summary>
    internal async Task TestFindSubtitleAsync(string arg)
    {
        var p = arg.Split('|');
        var q = (CurrentSubtitleQuery() ?? new SubtitleQuery()) with
        {
            Title = p[0],
            Year = p.Length > 1 && int.TryParse(p[1], out var y) ? y : null,
        };
        var list = await SearchOnlineSubtitlesAsync(q, CancellationToken.None);
        foreach (var c in list.Take(6)) Log.Info($"subtest: {c.Score:0} {c.Source} '{c.Release}' dl={c.Downloads} fps={c.Fps} hash={c.HashMatch} S{c.Season}E{c.Episode}");
        if (list.Count == 0) return;
        var msg = await ApplyOnlineSubtitleAsync(list[0], q, sync: p.Length > 2 && p[2] == "1", auto: false, CancellationToken.None);
        Log.Info("subtest: applied: " + msg);
    }

    /// <summary>Test hook: "title|year|season|episode|imdb" — each library's finds, and its best one downloaded and read.</summary>
    internal static async Task TestSourcesAsync(string arg)
    {
        var p = arg.Split('|');
        int? N(int i) => p.Length > i && int.TryParse(p[i], out var v) ? v : null;
        var q = new SubtitleQuery { Title = p[0], Year = N(1), Season = N(2), Episode = N(3), ImdbId = p.Length > 4 && p[4].Length > 0 ? p[4] : null };
        var list = await SubtitleSearch.SearchAsync(q, CancellationToken.None);
        foreach (var g in list.GroupBy(c => c.Source))
        {
            Log.Info($"srctest: {g.Key}: {g.Count()} found");
            foreach (var c in g.Take(3)) Log.Info($"srctest:   {c.Score:0} '{c.Release}' S{c.Season}E{c.Episode} pack={c.FullSeason} by={c.Uploader}");
            foreach (var c in g.Take(2))
            {
                try
                {
                    var (text, ext) = await SubtitleSearch.DownloadAsync(c, q, CancellationToken.None);
                    var cues = SubtitleParser.Parse(text, ext);
                    int fa = cues.Count(x => x.Text.Any(ch => ch is >= '؀' and <= 'ۿ'));
                    Log.Info($"srctest:   downloaded {c.Source} '{c.Release}': {cues.Count} lines ({fa} Persian), last {cues[^1].End:0} s");
                    break;
                }
                catch (Exception ex) { Log.Info($"srctest:   download failed {c.Source} '{c.Release}': {ex.Message}"); }
            }
        }
        Log.Info($"srctest: done, {list.Count} in all");
    }

    /// <summary>Test hook: "file|shift|ratio" (file "*" = the first external text track) — shows the subtitle moved by a known amount.</summary>
    internal void TestShiftSubtitle(string arg)
    {
        var p = arg.Split('|');
        if (p[0] == "*") p[0] = SubtitleTracks.First(t => t.IsExternal && t.IsText && t.ExternalFile != null && !t.ExternalFile.EndsWith("shifted-test.srt")).ExternalFile!;
        var cues = SubtitleParser.ParseFile(p[0]);
        double shift = double.Parse(p[1], CultureInfo.InvariantCulture), ratio = p.Length > 2 ? double.Parse(p[2], CultureInfo.InvariantCulture) : 1;
        var moved = SubtitleAligner.Apply(cues, new AlignResult(shift, ratio, 1, 1));
        var file = Path.Combine(AppPaths.CacheDir, "shifted-test.srt");
        File.WriteAllText(file, SubtitleParser.ToSrt(moved), new UTF8Encoding(true));
        Mpv.Command("sub-add", file, "select", "test shifted", "fa");
        Log.Info($"subtest: {cues.Count} cues moved by {shift} s × {ratio}");
    }

    // ------------------------------------------------------------ manual sync

    /// <summary>
    /// Aligns the subtitle on screen (an external file: downloaded or added by the viewer) to the
    /// speech. A plain shift goes into sub-delay; a frame-rate stretch rewrites the file.
    /// </summary>
    public async Task<string> SyncSelectedSubtitleAsync()
    {
        var item = _current;
        var track = SubtitleTracks.FirstOrDefault(t => t.IsSelected);
        if (item == null || !HasMedia) return L.T("چیزی در حال پخش نیست", "Nothing is playing");
        if (track is not { IsExternal: true, ExternalFile: { } file } || !File.Exists(file))
            return L.T("فقط زیرنویسی که فایل جداگانه دارد (دریافت‌شده یا افزوده‌شده) هم‌زمان می‌شود", "Only subtitles that have their own file (downloaded or added) can be synced");
        var cts = NewOnlineSubCts();
        OnlineSubBusy = true;
        OnlineSubState = item.Kind == MediaKind.File ? L.T("خواندن گفتار فیلم…", "Reading the film's speech…") : L.T("خواندن چند دقیقه از صدای فیلم (چند ده مگابایت دانلود)…", "Reading a few minutes of the film's audio (a few dozen MB download)…");
        try
        {
            var cues = await Task.Run(() => SubtitleParser.ParseFile(file), cts.Token);
            var r = await AlignToSpeechAsync(item, cues, cts.Token);
            if (_current != item) return "";
            string msg;
            if (r == null) msg = L.T("گفتار فیلم خوانده نشد؛ با Z و X دستی تنظیم کنید", "The film's speech couldn't be read; adjust by hand with Z and X");
            else if (!r.Confident) msg = L.T("جای مطمئنی برای زیرنویس پیدا نشد؛ با Z و X دستی تنظیم کنید", "No reliable position for the subtitles was found; adjust by hand with Z and X");
            else if (!r.IsChange) { SetSubDelay(0); msg = L.T("زمان‌بندی زیرنویس درست است", "The subtitle timing is right"); }
            else if (Math.Abs(r.Ratio - 1) < 1e-6)
            {
                SetSubDelay(r.Offset);
                msg = DescribeShift(r);
            }
            else
            {
                var fixedFile = Path.Combine(Path.GetDirectoryName(file)!, Path.GetFileNameWithoutExtension(file) + ".synced.srt");
                try { File.WriteAllText(fixedFile, SubtitleParser.ToSrt(SubtitleAligner.Apply(cues, r)), new UTF8Encoding(true)); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    fixedFile = Path.Combine(AppPaths.CacheDir, Guid.NewGuid().ToString("N") + ".synced.srt");
                    File.WriteAllText(fixedFile, SubtitleParser.ToSrt(SubtitleAligner.Apply(cues, r)), new UTF8Encoding(true));
                }
                SetSubDelay(0);
                Mpv.Command("sub-add", fixedFile, "select", (track.Title ?? L.T("زیرنویس", "Subtitles")) + L.T(" · هم‌زمان‌شده", " · synced"), track.Lang ?? "");
                msg = DescribeShift(r);
            }
            OnlineSubState = msg;
            Osd?.Invoke("", msg);
            return msg;
        }
        catch (OperationCanceledException) { return ""; }
        finally
        {
            if (_current == item) OnlineSubBusy = false;
        }
    }
}
