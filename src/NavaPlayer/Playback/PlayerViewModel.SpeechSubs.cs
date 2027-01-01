using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Threading;
using NavaPlayer.Services;
using NavaPlayer.Speech;
using NavaPlayer.Translation;
using static NavaPlayer.Translation.GeminiTranslator;

namespace NavaPlayer.Playback;

/// <summary>
/// Subtitles for a video that has none, from its sound, 90 seconds at a time: Whisper (on Groq's servers, with
/// the viewer's free Groq key) writes what is said and exactly when, and the translation engines put it into
/// Persian; without a Groq key, or when its hourly allowance is used up, Gemini listens and writes both. Without any
/// key (or when the viewer prefers it) <see cref="SpeechEngine"/> does the listening on this computer, with no limit.
/// Only on request (the Persian subtitle button on such a video), only for videos that can be read ahead (files,
/// links, YouTube; for live channels see PlayerViewModel.Hearing). The part playing and the
/// next two are kept ready; a jump starts from there. The text is cached, so a second viewing costs nothing.
/// The lines join the usual Persian subtitle display, the saved SRT, the voice dub and the video assistant.
/// </summary>
public sealed partial class PlayerViewModel
{
    private const double SpeechChunk = 90, SpeechOverlap = 1.5;
    private CancellationTokenSource? _speechCts;
    private string? _speechLanguage;
    private long? _speechTrack;
    private string _speechEngine = "";
    private bool _speechLocal;
    private string? _packRefused;

    /// <summary>Some engine can listen now: Whisper with a Groq key, or Gemini with quota left.</summary>
    private static bool CanHearSpeech => GroqSpeech.Ready || GeminiCanHear;
    private static bool GeminiCanHear => CanListen;

    /// <summary>Where the sound can be read from for this item (null: a live channel, or nothing readable).</summary>
    private (string Url, IReadOnlyDictionary<string, string>? Headers)? SpeechSource(PlaylistItem item)
    {
        if (IsLive || Duration <= 0 || item.Channel != null) return null;
        // (a playlist file on this computer may lead to a channel or film elsewhere)
        if (item.Kind == MediaKind.File) return File.Exists(item.Source) && Mpv.GetFlag("demuxer-via-network") != true ? (item.Source, null) : null;
        if (item.Resolved is { } r)
        {
            var url = !string.IsNullOrEmpty(r.AudioUrl) ? r.AudioUrl! : r.VideoUrl;
            return string.IsNullOrEmpty(url) || url.StartsWith("edl://", StringComparison.Ordinal) ? null : (url, r.Headers);
        }
        return Uri.TryCreate(item.Source, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" ? item.Readable : null;
    }

    private static string OnThisComputer => L.T("شنیدار همین کامپیوتر", "this computer");

    private void StartSpeechSubs(int gen, PlaylistItem item, (string Url, IReadOnlyDictionary<string, string>? Headers) src, bool local)
    {
        _speechLanguage = _spokenLanguage;
        _speechLocal = local;
        _packRefused = null;
        _speechTrack = SpeechAudioTrack();
        _speechEngine = local ? OnThisComputer : GroqSpeech.Ready ? "Whisper" : GeminiName;
        var session = new TranslationSession(Title, null, "gemini") { FromSpeech = true };
        _session = session;
        session.Changed += () => _ui.BeginInvoke(() => { if (_session == session) UpdatePersianStatus(); }, DispatcherPriority.Background);
        PersianOn = true;
        PersianAvailable = true;
        PersianSource = L.T("گفتار خود ویدیو (", "The video's own speech (") + _speechEngine + ")";
        Mpv.SetFlag("sub-visibility", false);
        session.Start(Position);
        session.SetSpeechStatus(L.T("ساخت زیرنویس از روی گفتار با ", "Making subtitles from the speech with ") + _speechEngine + "…");
        _speechCts = new CancellationTokenSource();
        Log.Info($"speech: subtitles from the sound of {(item.Kind == MediaKind.File ? Path.GetFileName(item.Source) : item.Kind.ToString())}");
        _ = SpeechLoopAsync(gen, item, session, src, _speechCts.Token);
    }

    private void StopSpeechSubs()
    {
        _speechCts?.Cancel();
        _speechCts = null;
    }

    private async Task SpeechLoopAsync(int gen, PlaylistItem item, TranslationSession session,
        (string Url, IReadOnlyDictionary<string, string>? Headers) src, CancellationToken ct)
    {
        var track = _speechTrack;
        int failures = 0;
        try
        {
            var key = SpeechCacheKey(item, session.Target, track, _speechLocal ? "local" + _spokenLanguage : null);
            var done = await Task.Run(() => LoadSpeechCache(key), ct);
            ct.ThrowIfCancellationRequested();
            foreach (var l in done.Values.SelectMany(x => x)) session.AddFinished(l.Start, l.End, l.Text, l.Fa);
            if (done.Count > 0) Log.Info($"speech: {done.Count} part(s) from the cache");
            while (!ct.IsCancellationRequested && gen == _persianGen && _session == session)
            {
                int total = (int)Math.Ceiling(Duration / SpeechChunk);
                int here = (int)(Math.Max(0, _lastTimePos) / SpeechChunk);
                int next = Enumerable.Range(here, 3).Where(k => k < total && !done.ContainsKey(k)).DefaultIfEmpty(-1).First();
                if (next < 0)
                {
                    int ready = here;
                    while (done.ContainsKey(ready)) ready++;
                    session.SetSpeechStatus(L.T("زیرنویس از روی گفتار (", "Subtitles from the speech (") + _speechEngine + L.T(")، آماده تا ", ") · ready up to ") + Fa.Time(Math.Min(Duration, ready * SpeechChunk), Duration >= 3600));
                    await Task.Delay(1500, ct);
                    continue;
                }
                double from = next * SpeechChunk;
                double clipStart = Math.Max(0, from - SpeechOverlap);
                double length = Math.Min(from + SpeechChunk + SpeechOverlap, Duration + 0.5) - clipStart;
                if (done.Count == 0 || next == here)
                    session.SetSpeechStatus(L.T("ساخت زیرنویس از روی گفتار با ", "Making subtitles from the speech with ") + _speechEngine + L.Sep + Fa.Time(from, Duration >= 3600) + "…");

                (List<SpeechLine> Lines, string Engine)? part;
                try { part = await HearPartAsync(session, src, track, clipStart, length, done.TryGetValue(next - 1, out var before) ? before : null, ct); }
                catch (GeminiException ex)
                {
                    Log.Info("speech: " + ex.Message);
                    // an hourly allowance: the work goes on by itself when it is back
                    if (ex.Kind == GeminiErrorKind.QuotaExhausted && ex.RetryAfter is { } wait && wait <= TimeSpan.FromMinutes(65) && !GeminiCanHear)
                    {
                        session.SetSpeechStatus(ex.Message + L.T(" — از ساعت ", " — continues at ") + Fa.AlwaysDigits(DateTime.Now.Add(wait).ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture)) + L.T(" ادامه می‌یابد", ""));
                        await Task.Delay(wait + TimeSpan.FromSeconds(2), ct);
                        continue;
                    }
                    if (ex.Fatal || ++failures >= 3) { session.SetSpeechStatus(ex.Message, true); break; }
                    session.SetSpeechStatus(_speechEngine + L.T(" پاسخ نداد؛ چند ثانیهٔ دیگر دوباره…", " didn't respond; trying again in a few seconds…"));
                    await Task.Delay(TimeSpan.FromSeconds(8), ct);
                    continue;
                }
                ct.ThrowIfCancellationRequested();
                if (_packRefused is { } missing)
                {
                    session.SetSpeechStatus(PackMissing(missing), true);
                    if (_session == session) SpeechPackNeeded?.Invoke(missing);
                    break;
                }
                if (part is not { } heard)
                {
                    if (++failures >= 3) { session.SetSpeechStatus(L.T("صدای این ویدیو برای ساخت زیرنویس خوانده نشد", "This video's audio couldn't be read to make subtitles"), true); break; }
                    await Task.Delay(3000, ct);
                    continue;
                }

                if (heard.Engine != _speechEngine)
                {
                    _speechEngine = heard.Engine;
                    if (_session == session) PersianSource = L.T("گفتار خود ویدیو (", "The video's own speech (") + heard.Engine + ")";
                }
                failures = 0;
                // the overlap at either end belongs to the neighbouring part
                var lines = heard.Lines.Select(l => new SpeechLine(clipStart + l.Start, clipStart + l.End, l.Text, l.Fa))
                    .Where(l => l.Start >= from - 0.01 && l.Start < from + SpeechChunk)
                    .ToList();
                done[next] = lines;
                foreach (var l in lines) session.AddFinished(l.Start, l.End, l.Text, l.Fa);
                Log.Info($"speech: part {next} ({from:0}s) → {lines.Count} lines ({_speechEngine})");
                var snapshot = new Dictionary<int, List<SpeechLine>>(done);
                await Task.Run(() => SaveSpeechCache(key, snapshot), ct);
            }
        }
        catch (OperationCanceledException) { /* subtitles off, another video */ }
        catch (Exception ex)
        {
            Log.Error("speech subtitles failed", ex);
            if (_session == session) session.SetSpeechStatus(L.T("ساخت زیرنویس از روی گفتار متوقف شد: ", "Making subtitles from the speech stopped: ") + ex.Message, true);
        }
    }

    /// <summary>One part, by whoever listens to this video. Null: its sound could not be read.</summary>
    private async Task<(List<SpeechLine> Lines, string Engine)?> HearPartAsync(TranslationSession session, (string Url, IReadOnlyDictionary<string, string>? Headers) src,
        long? track, double start, double length, List<SpeechLine>? before, CancellationToken ct)
    {
        if (!_speechLocal)
        {
            var clip = await AudioClipper.CutAsync(src.Url, start, length, track, src.Headers, ct);
            ct.ThrowIfCancellationRequested();
            if (clip == null) return null;
            try { return await HearAsync(session, clip, length, before, ct); }
            catch (GeminiException ex) when (SettingsService.Current.SpeechEngine != "online" && SpeechEngine.Ready)
            {
                Log.Info("speech: " + ex.Message + "; this computer listens instead");
                _speechLocal = true;
            }
        }
        var pcm = await AudioClipper.SamplesAsync(src.Url, start, length, track, src.Headers, ct);
        ct.ThrowIfCancellationRequested();
        if (pcm == null) return null;
        var (heard, language) = await Task.Run(() => HearHere(pcm, ct), ct);
        ct.ThrowIfCancellationRequested();
        return (heard.Count == 0 ? new() : await ToPersianAsync(session, heard, language, before, ct), OnThisComputer);
    }

    /// <summary>
    /// The sentences of a part, recognized here. The language is looked at in every part: a film can change it. A
    /// part in a language without a pack stays empty once the film's own language is known.
    /// </summary>
    private (List<GroqSpeech.Heard> Heard, string? Language) HearHere(float[] pcm, CancellationToken ct)
    {
        string? language = _spokenLanguage;
        if (language == null)
        {
            (string Language, double Sure)? best = null;
            foreach (int at in new[] { 30, 0, 60 })
            {
                int from = at * SpeechEngine.Rate;
                if (from > 0 && pcm.Length - from < 5 * SpeechEngine.Rate) continue;
                ct.ThrowIfCancellationRequested();
                if (SpeechEngine.Language(pcm.AsSpan(from)) is { } found && (best == null || found.Sure > best.Value.Sure)) best = found;
                if (best is { Sure: > 0.7 }) break;
            }
            if (best is not { } b) return (new(), null); // nobody speaks
            string code = SpeechPacks.Plain(b.Language);
            if (code != _speechLanguage && b.Sure < (_speechLanguage == null ? 0.6 : 0.85)) // not clear: the film's language, or one of those it knows
                code = _speechLanguage ?? SpeechPacks.Plain(SpeechEngine.Language(pcm, SpeechPacks.Installed.SelectMany(p => p.Languages))?.Language ?? code);
            if (SpeechPacks.InstalledFor(code) == null)
            {
                if (_speechLanguage == null) _packRefused = code;
                return (new(), code);
            }
            if (b.Sure >= 0.6) _speechLanguage ??= code;
            language = code;
        }
        else if (SpeechPacks.InstalledFor(language) == null) { _packRefused = language; return (new(), language); }
        var lines = SpeechText.Lines(SpeechEngine.Hear(pcm, language, ct));
        return (lines.Select(l => new GroqSpeech.Heard(l.Start, l.End, l.Text)).ToList(), language);
    }

    /// <summary>
    /// What is said in a clip, with its Persian: Whisper and the translation engines when the viewer has a
    /// Groq key (and its allowance is not used up), else Gemini, which listens and translates in one go.
    /// </summary>
    private async Task<(List<SpeechLine> Lines, string Engine)> HearAsync(TranslationSession session, byte[] clip, double length, List<SpeechLine>? before, CancellationToken ct)
    {
        if (GroqSpeech.Ready)
            try
            {
                var (heard, language) = await GroqSpeech.TranscribeAsync(clip, _speechLanguage, Title, ct);
                ct.ThrowIfCancellationRequested();
                // the language of a clip with enough speech holds for the whole video
                if (language != null && heard.Count >= 3) _speechLanguage ??= language;
                return (await ToPersianAsync(session, heard, language ?? _speechLanguage, before, ct), "Whisper");
            }
            catch (GeminiException ex) when (GeminiCanHear)
            {
                Log.Info("speech: Whisper — " + ex.Message + "; Gemini listens instead");
            }
        return await TranscribeAsync(clip, "audio/ogg", length, Title, ct);
    }

    /// <summary>Whisper's lines in the target language: as they are when the speech is in it already, else through the translation engines (Google's when none answers).</summary>
    private async Task<List<SpeechLine>> ToPersianAsync(TranslationSession session, List<GroqSpeech.Heard> heard, string? language, List<SpeechLine>? before, CancellationToken ct)
    {
        if (heard.Count == 0) return new();
        string?[] fa;
        if (TargetLanguage.Matches(language)) fa = heard.Select(h => (string?)h.Text).ToArray();
        else
        {
            var texts = heard.Select(h => h.Text).ToList();
            var ctx = new TranslationContext
            {
                Title = Title,
                Style = SettingsService.Current.TranslationStyle,
                SourceLangName = LangName(language),
                PrevContext = before is { Count: > 0 } ? string.Join("\n", before.TakeLast(4).Select(l => l.Text + " → " + l.Fa)) : null,
            };
            try { fa = await TranslateAsync(texts, ctx, ct); }
            catch (GeminiException ex)
            {
                Log.Info("speech: " + ex.Message + "; Google translates these lines");
                fa = new string?[texts.Count];
            }
            ct.ThrowIfCancellationRequested();
            var missing = Enumerable.Range(0, texts.Count).Where(i => string.IsNullOrWhiteSpace(fa[i])).ToList();
            if (missing.Count > 0)
            {
                string[] google;
                for (int attempt = 0; ; attempt++)
                    try { google = await GoogleTranslator.TranslateAsync(missing.Select(i => texts[i]).ToList(), TranslationSession.NormalizeLang(language), TargetLanguage.Code, ct); break; }
                    catch (Exception ex) when (!ct.IsCancellationRequested && GoogleTranslator.IsOutage(ex))
                    {
                        // what was heard is kept: it is translated when the site can be reached again
                        if (attempt == 1) session.SetSpeechStatus(L.T("اینترنت در دسترس نیست؛ ترجمه بعد از وصل شدن خودش ادامه می‌یابد", "No internet; the translation goes on by itself once it is back"), true);
                        await Net.WaitToRetryAsync(attempt, ct);
                    }
                ct.ThrowIfCancellationRequested();
                for (int k = 0; k < missing.Count; k++) fa[missing[k]] = google[k];
            }
        }
        var lines = new List<SpeechLine>();
        for (int i = 0; i < heard.Count; i++)
        {
            var text = TargetLanguage.Normalize(fa[i] ?? "");
            if (text.Length > 0) lines.Add(new SpeechLine(heard[i].Start, Math.Min(heard[i].End, heard[i].Start + 9), heard[i].Text, text));
        }
        return lines;
    }

    /// <summary>The sound the viewer hears, when it is one of the file's own tracks (a separate dub file is not).</summary>
    private long? SpeechAudioTrack() => AudioTracks.FirstOrDefault(t => t.IsSelected && !t.IsExternal)?.Id;

    internal static string SpeechCacheKey(PlaylistItem item, TargetLang target, long? track, string? engine = null)
    {
        string id;
        if (item.Kind == MediaKind.File && File.Exists(item.Source))
        {
            var fi = new FileInfo(item.Source);
            id = $"{fi.FullName}|{fi.Length}|{fi.LastWriteTimeUtc.Ticks}";
        }
        else id = HistoryService.KeyFor(item.Source);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"speech-v2|{target.Code}|{track}|{SpeechChunk}|{SettingsService.Current.TranslationStyle}|{id}{(engine == null ? "" : "|" + engine)}")))[..32];
    }

    private static string SpeechCacheFile(string key) => Path.Combine(AppPaths.SubtitleCacheDir, "speech-" + key + ".json");

    private static Dictionary<int, List<SpeechLine>> LoadSpeechCache(string key)
    {
        try
        {
            var f = SpeechCacheFile(key);
            if (File.Exists(f)) return JsonSerializer.Deserialize<Dictionary<int, List<SpeechLine>>>(PrivateStore.Read(f)) ?? new();
        }
        catch (Exception ex) { Log.Info("speech: cache unreadable: " + ex.Message); }
        return new();
    }

    private static void SaveSpeechCache(string key, Dictionary<int, List<SpeechLine>> parts)
    {
        try { PrivateStore.Write(SpeechCacheFile(key), JsonSerializer.Serialize(parts)); }
        catch (Exception ex) { Log.Info("speech: cache not saved: " + ex.Message); }
    }
}
