using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using NavaPlayer.Dubbing;
using NavaPlayer.Library;
using NavaPlayer.Services;

namespace NavaPlayer.Playback;

/// <summary>
/// A Persian dub from a dubbed copy of the film: found on a dub site (or a link or file the viewer
/// gives), its Persian sound taken out, lined up with this video by the two soundtracks and, when
/// the copy was cut or runs at another speed, rebuilt on the video's timeline. Where the dub has
/// nothing (a censored scene), the video's own sound plays.
/// </summary>
public sealed partial class PlayerViewModel
{
    [ObservableProperty] private bool _dubSyncBusy;

    private List<DubGap> _dubGaps = new();
    private string? _dubGapsFor;
    private bool _inDubGap;

    /// <summary>
    /// Makes a dub for the playing video from a dubbed copy (a link or a file) and puts it on.
    /// <paramref name="progress"/>: the stage's text and how far it is (0–1, or −1 when unknown).
    /// Returns what was done, in Persian.
    /// </summary>
    public async Task<string> MakeDubAsync(string source, IReadOnlyDictionary<string, string>? headers, string label,
        IProgress<(string Stage, double Fraction)>? progress, CancellationToken ct, bool allowWholeFile = false, bool audioFile = false)
    {
        var item = _current ?? throw new InvalidOperationException(L.T("چیزی در حال پخش نیست", "Nothing is playing"));
        if (!CanTakeDub) throw new InvalidOperationException(L.T("برای این پخش نمی‌شود دوبله گذاشت", "A dub can't be added to this playback"));
        double videoDuration = Duration;
        var own = AudioTracks.Where(t => !t.IsExternal).OrderByDescending(t => t.IsSelected).FirstOrDefault();
        string videoSource = item.Resolved?.VideoUrl is { Length: > 0 } v && item.Resolved.AudioUrl == null ? v : item.Resolved?.AudioUrl ?? item.Readable.Url;
        var videoHeaders = item.Readable.Headers;
        bool localVideo = item.Kind == MediaKind.File;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        DubSyncBusy = true;
        var temp = new List<string>();
        try
        {
            // 1. the Persian sound of the copy
            string dubAudio;
            bool isLocal = File.Exists(source);
            bool web = !isLocal && Uri.TryCreate(source, UriKind.Absolute, out var su) && su.Scheme is "http" or "https";
            string? fetched = null;
            audioFile |= web && Mp4Audio.LooksLikeAudio(source);
            if (web && !audioFile)
            {
                // a dubbed copy on the web: only its sound, never the whole film unless the viewer agreed
                // (a sound file — a site's «دانلود صوت» — is only sound: it is read as it is)
                if (Mp4Audio.LooksLikeMp4(source))
                    try
                    {
                        string stage = L.T("دریافت فقط صدای فارسی (بدون تصویر)…", "Downloading only the dubbed audio (no picture)…");
                        progress?.Report((stage, 0));
                        fetched = await Mp4Audio.FetchAsync(source, headers, Path.Combine(AppPaths.CacheDir, "dub-" + Guid.NewGuid().ToString("N")),
                            new Progress<double>(f => progress?.Report((stage, f))), ct);
                        temp.Add(fetched);
                    }
                    catch (AudioOnlyUnavailableException ex) when (!allowWholeFile) { throw new WholeFileNeededException(ex.Message); }
                    catch (AudioOnlyUnavailableException ex) { Log.Info("dubsync: sound alone not possible (" + ex.Message + "); reading the whole copy"); }
                else if (!allowWholeFile)
                    throw new WholeFileNeededException(L.T("صدای این نوع فایل (", "The audio of this file type (") + (Path.GetExtension(source.Split('?')[0]).TrimStart('.').ToUpperInvariant() is { Length: > 0 } e ? e : L.T("ناشناخته", "unknown")) + L.T(") جدا از تصویرش دریافت‌شدنی نیست", ") can't be downloaded apart from its picture"));
            }
            if (fetched != null) dubAudio = fetched;
            else if (isLocal && Path.GetExtension(source).ToLowerInvariant() is ".opus" or ".ogg" or ".mka" or ".m4a" or ".aac" or ".mp3" or ".ac3" or ".flac" or ".wav" or ".eac3" or ".dts")
                dubAudio = source; // already a sound file
            else
            {
                dubAudio = Path.Combine(AppPaths.CacheDir, "dub-" + Guid.NewGuid().ToString("N") + ".opus");
                temp.Add(dubAudio);
                var stage = isLocal ? L.T("جدا کردن صدای فارسی از فایل…", "Extracting the dubbed audio from the file…") : audioFile ? L.T("دریافت فایل صدای دوبله…", "Downloading the dub audio file…") : L.T("دریافت فایل دوبله و جدا کردن صدای فارسی…", "Downloading the dub file and extracting its audio…");
                progress?.Report((stage, 0));
                var err = await DubRender.ExtractAsync(source, headers, dubAudio, new Progress<double>(f => progress?.Report((stage, f))), ct);
                if (err != null) throw new InvalidOperationException(err);
            }
            var probe = await Task.Run(() => { using var j = new MpvJob(); return j.Probe(dubAudio, ct); }, ct);
            if (probe == null || probe.Value.Tracks.Count == 0) throw new InvalidOperationException(L.T("صدای دوبله خوانده نشد", "The dub audio couldn't be read"));
            var dubTrack = DubRender.PickPersian(probe.Value.Tracks)!;
            double dubDuration = probe.Value.Duration;

            // 2. the two soundtracks' prints
            progress?.Report((L.T("خواندن صدای دوبله…", "Reading the dub audio…"), 0));
            var dubPrint = await AudioPrint.ReadAsync(dubAudio, dubTrack.Id, 0, dubDuration > 0 ? dubDuration : 4 * 3600, null,
                new Progress<double>(f => progress?.Report((L.T("خواندن صدای دوبله…", "Reading the dub audio…"), f))), ct) ?? throw new InvalidOperationException(L.T("صدای دوبله خوانده نشد", "The dub audio couldn't be read"));
            var videoPrints = new List<AudioPrint>();
            if (localVideo)
            {
                progress?.Report((L.T("خواندن صدای ویدیو…", "Reading the video's audio…"), 0));
                var p = await AudioPrint.ReadAsync(videoSource, own?.Id, 0, videoDuration > 0 ? videoDuration : 4 * 3600, null,
                    new Progress<double>(f => progress?.Report((L.T("خواندن صدای ویدیو…", "Reading the video's audio…"), f))), ct);
                if (p != null) videoPrints.Add(p);
            }
            else
            {
                // a link: a minute here and there (reading all of it would download the film again)
                progress?.Report((L.T("خواندن بخش‌هایی از صدای ویدیو…", "Reading parts of the video's audio…"), -1));
                int n = (int)Math.Clamp(videoDuration / 360, 8, 24);
                var windows = Enumerable.Range(0, n).Select(i => (Start: (i + 0.5) * videoDuration / n - 30, Length: 60.0))
                    .Where(w => w.Start >= 0 && w.Start + w.Length <= videoDuration).ToList();
                videoPrints = await AudioPrint.ReadWindowsAsync(videoSource, own?.Id, windows, videoHeaders, ct) ?? new();
            }
            if (videoPrints.Count == 0) throw new InvalidOperationException(L.T("صدای ویدیو خوانده نشد", "The video's audio couldn't be read"));

            // 3. the match (a link: the stretches around each cut are read and the match done again)
            progress?.Report((L.T("مقایسهٔ دو صدا و پیدا کردن جای هر بخش…", "Comparing the two soundtracks and placing every part…"), -1));
            var result = await Task.Run(() => DubAligner.Align(videoPrints, dubPrint, videoDuration, dubDuration), ct);
            for (int round = 0; round < 3 && result.Map != null && result.Needs.Count > 0 && !localVideo; round++)
            {
                var more = result.Needs.Select(nd => (Start: Math.Max(0, nd.Start), Length: Math.Min(nd.End - nd.Start, 900.0))).ToList();
                progress?.Report((L.T("خواندن صدای ویدیو در جای برش‌ها…", "Reading the video's audio around the cuts…"), -1));
                var extra = await AudioPrint.ReadWindowsAsync(videoSource, own?.Id, more, videoHeaders, ct);
                if (extra == null || extra.Count == 0) break;
                videoPrints.AddRange(extra);
                result = await Task.Run(() => DubAligner.Align(videoPrints, dubPrint, videoDuration, dubDuration), ct);
            }
            var map = result.Map ?? throw new InvalidOperationException(result.Failure ?? L.T("هم‌زمانی پیدا نشد", "No sync found"));

            // 4. the dub file for the video (an earlier one of the same name comes off the player first)
            string final = DubFileFor(item, label);
            DetachDubFile(final);
            double delay = 0;
            // a plain shift needs no new file, unless the sound came as raw AAC/AC-3 (kept as Opus)
            if (map.IsPlainShift && (dubAudio == source || dubAudio.EndsWith(".opus", StringComparison.OrdinalIgnoreCase)))
            {
                delay = map.Delay;
                if (dubAudio == source) final = source; // the viewer's own file, used as it is
                else if (DubRender.Replace(dubAudio, final) is { } moveError) throw new InvalidOperationException(moveError);
            }
            else
            {
                progress?.Report((L.T("ساختن صدای دوبلهٔ هم‌زمان با تصویر…", "Building the dub audio in sync with the picture…"), 0));
                var err = await DubRender.ConformAsync(dubAudio, dubTrack.Channels, map, final, new Progress<double>(f => progress?.Report((L.T("ساختن صدای دوبلهٔ هم‌زمان با تصویر…", "Building the dub audio in sync with the picture…"), f))), ct);
                if (err != null) throw new InvalidOperationException(err);
            }
            DubRender.SaveGaps(final, map.Gaps);
            if (_current != item) return "";
            AddSyncedDub(final, delay);
            var msg = Describe(map);
            Log.Info($"dubsync: done in {sw.Elapsed.TotalSeconds:0} s → {final} ({msg})");
            return msg;
        }
        finally
        {
            foreach (var f in temp) try { if (File.Exists(f)) File.Delete(f); } catch { /* best effort */ }
            if (_current == item) DubSyncBusy = false;
        }
    }

    /// <summary>Where a made dub is kept: beside a local video (found there next time), else in Nava's data folder.</summary>
    private static string DubFileFor(PlaylistItem item, string label)
    {
        var safe = string.Concat(label.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch)).Trim();
        if (safe.Length > 40) safe = safe[..40];
        string tag = L.T(".دوبله فارسی", ".dub") + (safe.Length > 0 ? " (" + safe + ")" : "") + ".opus";
        if (item.Kind == MediaKind.File)
        {
            try
            {
                var folder = Path.GetDirectoryName(item.Source)!;
                // can we write there? (a throwaway file: an earlier dub of the same name is left alone)
                using (File.Create(Path.Combine(folder, ".nava-" + Guid.NewGuid().ToString("N")), 1, FileOptions.DeleteOnClose)) { }
                return Path.Combine(folder, Path.GetFileNameWithoutExtension(item.Source) + tag);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Info("dubsync: cannot write beside the video: " + ex.Message); }
        }
        var dir = Path.Combine(AppPaths.DataDir, "dubs");
        Directory.CreateDirectory(dir);
        var stem = MetadataService.NamePath(item.Source) is { } np ? Path.GetFileNameWithoutExtension(np) : item.NameHint ?? "video";
        stem = string.Concat(stem.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));
        if (stem.Length > 60) stem = stem[..60];
        return Path.Combine(dir, stem + "-" + Math.Abs(item.Source.GetHashCode()).ToString("x", CultureInfo.InvariantCulture) + tag);
    }

    private static string Describe(DubMap map)
    {
        var parts = new List<string>();
        if (map.IsPlainShift)
            parts.Add(Math.Abs(map.Delay) < 0.05 ? L.T("از قبل هم‌زمان بود", "was already in sync") : L.T("دوبله ", "dub plays ") + Fa.Digits(Math.Abs(map.Delay).ToString("0.00", CultureInfo.InvariantCulture)) + L.T(" ثانیه ", " seconds ") + (map.Delay > 0 ? L.T("دیرتر", "later") : L.T("زودتر", "earlier")) + L.T(" پخش می‌شود", ""));
        else
        {
            if (Math.Abs(map.Ratio - 1) > 2e-5) parts.Add(L.T("سرعت دوبله با تصویر یکی شد (", "Dub speed matched to the picture (") + Fa.Digits(((map.Ratio - 1) * 100).ToString("+0.00;-0.00", CultureInfo.InvariantCulture)) + L.T("٪)", "%)"));
            int cuts = map.Segments.Count - 1;
            if (cuts > 0) parts.Add(Fa.Digits(cuts.ToString()) + L.T(" برش پیدا و جبران شد", " cuts found and compensated"));
        }
        var missing = map.Gaps.Where(g => g.Length >= 1).ToList();
        if (missing.Count > 0)
            parts.Add(Fa.Digits(missing.Count.ToString()) + L.T(" بخش (", " parts (") + Fa.Digits(missing.Sum(g => g.Length).ToString("0", CultureInfo.InvariantCulture)) + L.T(" ثانیه) در دوبله نبود؛ آنجا صدای اصلی پخش می‌شود", " seconds) weren't in the dub; the original audio plays there"));
        return L.T("دوبلهٔ هم‌زمان روی ویدیو قرار گرفت، ", "Synced dub added to the video · ") + string.Join(L.Sep, parts);
    }

    /// <summary>Takes a dub file off the player (so it can be written again); it stays in the item's list.</summary>
    private void DetachDubFile(string path)
    {
        foreach (var t in AudioTracks.Where(t => t.IsExternal && string.Equals(t.ExternalFile, path, StringComparison.OrdinalIgnoreCase)).ToList())
        {
            if (t.IsSelected) Mpv.SetString("aid", AudioTracks.FirstOrDefault(x => !x.IsExternal)?.Id.ToString(CultureInfo.InvariantCulture) ?? "auto");
            Mpv.Command("audio-remove", t.Id.ToString(CultureInfo.InvariantCulture));
        }
    }

    /// <summary>Puts a synced dub on the video with its delay (replacing an earlier copy of the same file).</summary>
    private void AddSyncedDub(string path, double delay)
    {
        var item = _current;
        if (item == null) return;
        foreach (var t in AudioTracks.Where(t => t.IsExternal && string.Equals(t.ExternalFile, path, StringComparison.OrdinalIgnoreCase)).ToList())
            Mpv.Command("audio-remove", t.Id.ToString(CultureInfo.InvariantCulture));
        item.DubFiles.RemoveAll(f => string.Equals(f, path, StringComparison.OrdinalIgnoreCase));
        item.DubFiles.Insert(0, path);
        AttachDub(path, select: true);
        item.ActiveDub = path;
        item.DubDelay = delay;
        Mpv.SetDouble("audio-delay", delay);
        _dubGapsFor = null; // read again
        RememberDubs();
        OnPropertyChanged(nameof(HasDubs));
    }

    /// <summary>In a stretch the dub lacks, the video's own sound plays; after it, the dub again.</summary>
    private void CheckDubGaps(double t)
    {
        var item = _current;
        var dub = item?.ActiveDub;
        if (item == null || dub == null)
        {
            _dubGapsFor = null;
            _inDubGap = false;
            return;
        }
        if (_dubGapsFor != dub)
        {
            _dubGaps = DubRender.LoadGaps(dub);
            _dubGapsFor = dub;
            _inDubGap = false;
        }
        if (_dubGaps.Count == 0) return;
        bool inGap = false;
        foreach (var g in _dubGaps) if (t >= g.Start && t < g.End - 0.05) { inGap = true; break; }
        if (inGap == _inDubGap) return;
        var dubTrack = AudioTracks.FirstOrDefault(x => x.IsExternal && string.Equals(x.ExternalFile, dub, StringComparison.OrdinalIgnoreCase));
        var own = AudioTracks.FirstOrDefault(x => !IsDubTrack(x, item));
        if (inGap && own == null) return;
        if (!inGap && dubTrack == null) return;
        _inDubGap = inGap;
        // straight to mpv (not SetAudioTrack): the viewer's choice of the dub stays as it is
        Mpv.SetString("aid", (inGap ? own! : dubTrack!).Id.ToString(CultureInfo.InvariantCulture));
        Mpv.SetDouble("audio-delay", inGap ? 0 : item.DubDelay);
        Log.Info($"dubsync: {(inGap ? "the dub has nothing here; the video's own sound" : "back to the dub")} at {t:0.0} s");
    }

    /// <summary>Test hook: "source|label" — a dub made from a dubbed copy, logged.</summary>
    internal async Task TestMakeDubAsync(string arg)
    {
        var p = arg.Split('|');
        long last = 0;
        var msg = await MakeDubAsync(p[0], null, p.Length > 1 ? p[1] : "test", new Progress<(string Stage, double Fraction)>(s =>
        {
            long now = Environment.TickCount64;
            if (now - last < 2000 && s.Fraction is > 0 and < 1) return;
            last = now;
            Log.Info($"dubtest: {s.Stage} {(s.Fraction >= 0 ? (s.Fraction * 100).ToString("0", CultureInfo.InvariantCulture) + "%" : "")}");
        }), CancellationToken.None);
        Log.Info("dubtest: " + msg);
    }
}
