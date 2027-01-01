using System.Globalization;
using System.Text.Json;
using System.Windows.Threading;
using NavaPlayer.Services;
using NavaPlayer.Speech;
using NavaPlayer.Translation;

namespace NavaPlayer.Playback;

/// <summary>
/// Subtitles for a live channel (or an online film) without any, from its sound, on this computer: the sound is taken
/// from what the player has already downloaded (<see cref="CacheSound"/>), written down by <see cref="SpeechEngine"/>
/// and translated line by line like a channel's own captions.
///
/// A sentence can only be translated once it has been said to its end, so the sound has to be known some nine seconds
/// before it is heard. A film is downloaded that far ahead by itself. A channel is not: it goes back a few seconds,
/// once, within what is in memory, and plays from there; where that is not possible the subtitles come as much later.
/// </summary>
public sealed partial class PlayerViewModel
{
    private const double HearAhead = 9;       // what a sentence, its recognition and its translation take
    private const double LongestPiece = 14;   // heard at once (the sound not yet made into lines is heard again)
    private const double TranslationTakes = 1.5;

    private CancellationTokenSource? _hearCts;
    /// <summary>The subtitles on screen come from listening to what is in the player's memory.</summary>
    internal bool Hearing => _hearCts != null;
    /// <summary>How much later than the speech the lines are shown, when the sound can't be known early enough.</summary>
    private double _hearLag;
    /// <summary>How far the channel was taken back for the subtitles.</summary>
    private double _hearBack;
    /// <summary>The channel whose own caption track turned out to be empty or broken: it is listened to instead.</summary>
    private string? _emptyCaptions;
    private int _captionsWhileHearing;

    private (string Of, string Code)? _said;
    private string? _spokenLanguage => _said is { } s && s.Of == SpokenKey ? s.Code : null;
    private string SpokenKey => _current?.Channel?.Key ?? _current?.Source ?? "";
    /// <summary>The language the viewer says is spoken in what is playing; null: it is recognized.</summary>
    public string? SpokenLanguage => _spokenLanguage;

    /// <summary>Makes subtitles from the sound, in the language the viewer says is spoken (null: Nava finds out).</summary>
    public void SpeakIn(string? language)
    {
        _said = language == null ? null : (SpokenKey, language);
        StartFromSound();
    }

    /// <summary>The pack window, for the language of what plays where it is known.</summary>
    public void ChooseSpokenLanguage() => SpeechPackNeeded?.Invoke(_spokenLanguage ?? (SpeechEngine.Ready || _current == null ? null : GuessSpokenLanguage(_current)));

    /// <summary>Where the listening happens, for the subtitle panel.</summary>
    public string HearingHint => UsesOnlineSpeech
        ? L.T("بدون زیرنویس، صدا به سرویس آنلاین فرستاده می‌شود تا متن و ترجمه شود.", "Without subtitles, the sound is sent to an online service that writes and translates it.")
        : L.T("بدون زیرنویس، نوا آن را از روی صدا می‌سازد. شنیدن روی همین کامپیوتر است و فقط متن برای ترجمه می‌رود.", "Without subtitles, Nava makes them from the sound. It listens on this computer; only the text goes to the translator.");

    /// <summary>A language pack is wanted before this can be heard (the language, where it is known).</summary>
    public event Action<string?>? SpeechPackNeeded;

    /// <summary>There is sound that can be made into subtitles.</summary>
    public bool CanHear => HasMedia && !IsAudioOnly && AudioTracks.Count > 0 && (SpeechEngine.Available || CanHearSpeech);

    /// <summary>The tracks or the settings changed.</summary>
    public void RefreshCanHear() { OnPropertyChanged(nameof(CanHear)); OnPropertyChanged(nameof(HearingHint)); }

    /// <summary>Subtitles from the sound, also where the film has some of its own.</summary>
    public void StartFromSound()
    {
        if (!CanHear || _current == null) return;
        NoteTvPersianChoice(true);
        _ = StartPersianAsync(userInitiated: true, fromSound: true);
    }

    private static bool UsesOnlineSpeech => SettingsService.Current.SpeechEngine switch
    {
        "local" => false,
        "online" => true,
        _ => CanHearSpeech || !SpeechEngine.Available,
    };

    /// <summary>
    /// Nothing to translate was found in what is playing: its sound is listened to. On the viewer's wish only; on TV
    /// that wish goes with them to the next channel. False when nothing was started or said.
    /// </summary>
    private bool TryFromSound(int gen, PlaylistItem item, bool asked)
    {
        if (!asked && !(TvPersianWanted && SpeechEngine.Ready)) return false;
        if (AudioTracks.Count == 0 || IsAudioOnly) return false;
        var readable = SpeechSource(item);
        if (readable is { } online && UsesOnlineSpeech)
        {
            if (CanHearSpeech)
            {
                StartSpeechSubs(gen, item, online, local: false);
                Osd?.Invoke("", L.T("این ویدیو زیرنویس ندارد — ", "This video has no subtitles — ") + _speechEngine + L.T(" از روی گفتار زیرنویس می‌سازد", " is making subtitles from the speech"));
                return true;
            }
            PersianAvailable = false;
            PersianStatus = GeminiTranslator.IsBlocked && !string.IsNullOrWhiteSpace(SettingsService.Current.GeminiApiKey)
                ? L.T("این ویدیو زیرنویس ندارد — ساخت زیرنویس از روی گفتار پس از برگشتن سهمیهٔ Gemini ممکن است (", "This video has no subtitles — making subtitles from speech will be possible once the Gemini quota is back (") + GeminiTranslator.QuotaNote + L.T(")؛ با کلید رایگان Groq (تنظیمات) همین حالا هم می‌شود", "); with a free Groq key (Settings) it works right now")
                : L.T("این ویدیو زیرنویس ندارد — با کلید رایگان Groq یا Gemini (تنظیمات)، نوا از روی گفتار زیرنویس می‌سازد", "This video has no subtitles — with a free Groq or Gemini key (Settings), Nava makes subtitles from the speech");
            Osd?.Invoke("", PersianStatus);
            return true;
        }
        if (!SpeechEngine.Available) return false;
        if (!SpeechEngine.Ready)
        {
            PersianAvailable = false;
            PersianStatus = L.T("زیرنویس ندارد — با یک بستهٔ زبان، نوا آن را از روی صدا می‌سازد", "No subtitles here — with a language pack, Nava makes them from the sound");
            SpeechPackNeeded?.Invoke(GuessSpokenLanguage(item));
            return true;
        }
        // a film on this computer, or one whose sound has an address of its own, is read well ahead; everything else is heard from the player's memory
        if (readable is { } src && (item.Kind == MediaKind.File || !string.IsNullOrEmpty(item.Resolved?.AudioUrl))) StartSpeechSubs(gen, item, src, local: true);
        else StartHearing(gen, item);
        if (asked) Osd?.Invoke("", L.T("نوا زیرنویس را از روی صدا می‌سازد", "Nava is making subtitles from the sound"));
        return true;
    }

    private string? GuessSpokenLanguage(PlaylistItem item)
    {
        var track = AudioTracks.FirstOrDefault(t => t.IsSelected)?.Lang ?? item.Resolved?.OriginalLanguage;
        var code = TranslationSession.NormalizeLang(track).Split('-')[0];
        return SpeechPacks.For(code) != null ? code : null;
    }

    private void StartHearing(int gen, PlaylistItem item)
    {
        var session = new TranslationSession(Title, _spokenLanguage, PersianEngine) { Hears = true };
        AttachMemory(session);
        _session = session;
        session.Changed += () => _ui.BeginInvoke(() => { if (_session == session) UpdatePersianStatus(); }, DispatcherPriority.Background);
        PersianOn = true;
        PersianAvailable = true;
        PersianSource = L.T("صدای پخش، روی همین کامپیوتر", "The sound, on this computer");
        Mpv.SetFlag("sub-visibility", false);
        _hearCts = new CancellationTokenSource();
        _hearLag = _hearBack = 0;
        _captionsWhileHearing = 0;
        if (item.Channel != null) ApplyTvCache(); // room for the sound ahead
        session.Start(Position);
        Log.Info("hearing: subtitles from the sound of " + (item.Channel != null ? "a channel" : "an online film"));
        var ct = _hearCts.Token;
        _ = Task.Run(() => HearLoopAsync(gen, item, session, ct), ct);
    }

    private void StopHearing()
    {
        if (_hearCts == null) return;
        _hearCts.Cancel();
        _hearCts = null;
        _hearLag = 0;
        if (_hearBack > 0 && _liveAt >= 0) _liveAt += _hearBack; // the chip offers the way back to live
        _hearBack = 0;
        if (HasMedia && IsChannelMode) ApplyTvCache();
    }

    // ------------------------------------------------------------------ what is in memory

    /// <summary>The stretch in the player's memory around a time, the latest moment in it one can jump to, and whether the film ends with it.</summary>
    internal (double Start, double End, double Reach, bool Last)? InMemory(double at)
    {
        try
        {
            if (Mpv.GetString("demuxer-cache-state") is not { Length: > 2 } json) return null;
            using var doc = JsonDocument.Parse(json);
            bool eof = doc.RootElement.TryGetProperty("eof-cached", out var e) && e.ValueKind == JsonValueKind.True;
            double newest = doc.RootElement.TryGetProperty("cache-end", out var c) && c.ValueKind == JsonValueKind.Number ? c.GetDouble() : 0;
            if (!doc.RootElement.TryGetProperty("seekable-ranges", out var ranges)) return null;
            foreach (var r in ranges.EnumerateArray())
            {
                double start = r.GetProperty("start").GetDouble(), end = r.GetProperty("end").GetDouble();
                if (at < start - 1 || at > end + 1) continue;
                // a stretch one can jump to ends at the last key frame; what came after it, seconds on many channels, is there too
                return (start, newest > end && newest < end + 20 ? newest - 0.1 : end, end, eof);
            }
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException) { }
        return null;
    }

    /// <summary>Which stretches have been listened to.</summary>
    internal sealed class HeardParts
    {
        private readonly List<(double From, double To)> _parts = new();

        /// <summary>Where the next stretch that has been begins (after a jump back, something may be left between two).</summary>
        public double Until(double from)
        {
            foreach (var p in _parts) if (p.From > from) return p.From;
            return double.PositiveInfinity;
        }

        /// <summary>The first moment from a time on that has not been.</summary>
        public double Next(double from)
        {
            foreach (var p in _parts)
                if (p.From <= from + 0.3 && p.To > from) from = p.To;
            return from;
        }

        public void Add(double from, double to)
        {
            if (to <= from) return;
            int i = 0;
            while (i < _parts.Count && _parts[i].To < from - 0.3) i++;
            while (i < _parts.Count && _parts[i].From <= to + 0.3)
            {
                from = Math.Min(from, _parts[i].From);
                to = Math.Max(to, _parts[i].To);
                _parts.RemoveAt(i);
            }
            _parts.Insert(i, (from, to));
            if (_parts.Count > 200) _parts.RemoveAt(0);
        }
    }

    // ------------------------------------------------------------------ listening

    private async Task HearLoopAsync(int gen, PlaylistItem item, TranslationSession session, CancellationToken ct)
    {
        bool live = item.Channel != null || IsLive || Duration <= 0;
        var heard = new HeardParts();
        var late = new Queue<double>();
        string? language = _spokenLanguage, doubt = null, refused = null;
        double checkedAt = double.NegativeInfinity, triedFrom = -1, triedTo = -1;
        int unread = 0, jumps = 0, sinceJump = 0, lines = 0;
        bool first = true;
        long began = Environment.TickCount64;
        session.HeardIn(language);
        try
        {
            // a channel opened as a mere link or from a playlist file: its length is what has come in so far, and grows
            double length0 = Duration;
            if (!live && InMemory(_lastTimePos) is { Last: false } have && length0 - have.End < 5) await Task.Delay(1200, ct);
            while (!ct.IsCancellationRequested && gen == _persianGen)
            {
                double pos = _lastTimePos;
                live |= Duration > length0 + 0.5;
                if (InMemory(pos) is not { } memory) { await Task.Delay(400, ct); continue; }
                // at the start also what was just said: a channel goes back to it (see below), and the language shows sooner
                double from = heard.Next(Math.Max(memory.Start + 0.1, pos - (first && (live || language == null) ? HearAhead : _hearLag + 0.5)));
                double until = heard.Until(from);
                if (until - from < 0.6) { heard.Add(from, until); continue; }
                if (until < memory.End) memory = (memory.Start, until, memory.Reach, true); // a gap: heard to its end
                double ahead = memory.End - from;
                bool last = memory.Last && ahead <= LongestPiece, catchingUp = ahead > LongestPiece;
                if (ahead < (last ? 0.3 : 1.2) || from > pos + 90) { await Task.Delay(last ? 1500 : 300, ct); continue; }
                if (from == triedFrom && memory.End - triedTo < 0.5) { await Task.Delay(200, ct); continue; } // nothing new came in
                (triedFrom, triedTo) = (from, memory.End);

                long started = Environment.TickCount64;
                var piece = CacheSound.Read(Mpv, from, from + Math.Min(ahead, LongestPiece), ct, memory.Reach);
                ct.ThrowIfCancellationRequested();
                if (piece is not { } sound)
                {
                    if (++unread == 6) session.SetSpeechStatus(L.T("صدای این پخش برای ساخت زیرنویس خوانده نشد", "The sound could not be read to make subtitles"), true);
                    await Task.Delay(Math.Min(5000, 700 * unread), ct);
                    continue;
                }
                if (unread >= 6) session.HeardIn(language);
                unread = 0;
                double heardTo = sound.Start + sound.Pcm.Length / (double)CacheSound.Rate, length = heardTo - sound.Start;

                // ---- which language
                if (_spokenLanguage == null && (language == null ? length >= 4 || last : heardTo - checkedAt > 20 && length >= 5))
                {
                    var found = SpeechEngine.Language(sound.Pcm);
                    ct.ThrowIfCancellationRequested();
                    if (found is { } f)
                    {
                        string code = SpeechPacks.Plain(f.Language);
                        if (f.Sure < 0.6 && SpeechPacks.InstalledFor(code) == null) // not clear: more likely one of those it knows
                            code = SpeechPacks.Plain(SpeechEngine.Language(sound.Pcm, SpeechPacks.Installed.SelectMany(p => p.Languages))?.Language ?? code);
                        if (language == null)
                        {
                            if (f.Sure >= 0.6 || length >= 10 || last) { language = code; checkedAt = heardTo; Log.Info($"hearing: {code} ({f.Sure:0.00})"); }
                        }
                        else if (code == language || f.Sure < 0.8) { doubt = null; checkedAt = heardTo; }
                        else if (doubt == code) { Log.Info($"hearing: {language} → {code} ({f.Sure:0.00})"); language = code; doubt = null; checkedAt = heardTo; }
                        else { doubt = code; checkedAt = heardTo - 14; } // looked at again soon: one foreign guest does not change the channel's language
                    }
                    session.HeardIn(language);
                    if (language == null)
                    {
                        if (found == null && length > 3) heard.Add(from, heardTo - 1.5); // nobody speaks
                        await Task.Delay(400, ct);
                        continue;
                    }
                }
                if (language == null) { await Task.Delay(300, ct); continue; }

                if (SpeechPacks.InstalledFor(language) == null)
                {
                    if (refused != language)
                    {
                        refused = language;
                        session.SetSpeechStatus(PackMissing(language), true);
                        string wanted = language;
                        if (!_hearQuiet) _ = _ui.BeginInvoke(() => { if (_session == session) SpeechPackNeeded?.Invoke(wanted); });
                    }
                    heard.Add(from, heardTo - 6);
                    if (_spokenLanguage == null) language = null; // the next programme may be in a language it knows
                    await Task.Delay(3000, ct);
                    continue;
                }
                if (refused != null) { refused = null; session.HeardIn(language); }

                // ---- the words
                var words = SpeechEngine.Hear(sound.Pcm, language, ct).Select(w => new SpokenWord(w.Start + sound.Start, w.End + sound.Start, w.Text)).ToList();
                int settled = last ? words.Count : SpeechText.Settled(words, heardTo);
                if (MainWindow.IsTestMode) Log.Info($"heard {from:0.00}→{sound.Start:0.00}-{heardTo:0.00} at {pos:0.0}: {settled}/{words.Count} {string.Join(" ", words.Select(w => $"{w.Text}@{w.Start:0.0}"))}");
                if (settled == 0)
                {
                    if (words.Count == 0) heard.Add(from, last ? memory.End + 0.1 : heardTo - 2); // the first word of a sentence is only recognized with the next ones
                    else if (words[0].Start - from > 1.5) heard.Add(from, words[0].Start - 0.4);
                    else if (length >= LongestPiece - 0.5) heard.Add(from, from + 2); // never stands still
                }
                else
                {
                    var made = SpeechText.Lines(words.GetRange(0, settled));
                    lines += made.Count;
                    double upTo = settled < words.Count ? (words[settled - 1].End + words[settled].Start) / 2 : Math.Min(words[settled - 1].End + 0.4, heardTo - 0.1);
                    heard.Add(from, last && settled == words.Count ? memory.End + 0.1 : Math.Max(upTo, from + 0.5));

                    // ---- in time?
                    sinceJump++;
                    pos = _lastTimePos;
                    late.Enqueue(first ? HearAhead - (memory.End - pos) : pos + TranslationTakes - made[0].Start);
                    while (late.Count > 4) late.Dequeue();
                    double worst = late.Max();
                    bool wait = !first && sinceJump < 2; // one long sentence is no reason
                    if (live && worst > 0.7 && jumps < 3 && !wait && !IsPaused)
                    {
                        double back = Math.Clamp(worst + 1, 2, 12);
                        if (pos - memory.Start - 0.5 >= back) // a channel just opened first has to play that long
                        {
                            jumps++;
                            sinceJump = 0;
                            late.Clear();
                            worst = 0;
                            double target = pos - back;
                            _ = _ui.BeginInvoke(() => { if (_session == session && !ct.IsCancellationRequested) GoBackForSubtitles(target, back); });
                        }
                    }
                    _hearLag = Math.Clamp(worst, 0, 10) < 0.3 ? 0 : Math.Clamp(worst, 0, 10);
                    session.AddHeard(made); // only now: with the old delay the first line would flash up too early
                    first = false;
                    if (lines == made.Count) Log.Info($"hearing: first lines after {(Environment.TickCount64 - began) / 1000.0:0.0} s, {memory.End - pos:0.0} s ahead, lag {_hearLag:0.0}");
                }
                long took = Environment.TickCount64 - started;
                // a slow processor listens less often, so that it is never busy with this more than a quarter of the time
                await Task.Delay((int)Math.Min(8000, catchingUp ? took : Math.Max(1000, took * 3)), ct);
            }
        }
        catch (OperationCanceledException) { /* subtitles off, another channel */ }
        catch (Exception ex)
        {
            Log.Error("hearing failed", ex);
            session.SetSpeechStatus(L.T("ساخت زیرنویس از روی صدا متوقف شد: ", "Making subtitles from the sound stopped: ") + ex.Message, true);
        }
    }

    /// <summary>The viewer went on to this channel with subtitles on: a missing pack is only mentioned.</summary>
    private bool _hearQuiet;

    private static string PackMissing(string language) =>
        L.T($"گفتار به زبان {SpeechPacks.NameOf(language)} است و بستهٔ این زبان نصب نیست", $"{SpeechPacks.NameOf(language)} is spoken here, and its language pack is not installed");

    private void GoBackForSubtitles(double target, double back)
    {
        if (!HasMedia || IsPaused) return;
        Mpv.CommandAsync("seek", target.ToString("0.###", CultureInfo.InvariantCulture), "absolute+exact");
        _hearBack += back;
        if (_liveAt >= 0) _liveAt = Math.Max(0, _liveAt - back); // this is "live" now, as long as the subtitles are on
        Log.Info($"hearing: {back:0.0} s back, so that the lines are ready in time");
        Osd?.Invoke("", L.T($"پخش {Fa.Digits(Math.Round(back).ToString(CultureInfo.InvariantCulture))} ثانیه عقب‌تر رفت تا زیرنویس به‌موقع برسد",
            $"Went back {Math.Round(back)} seconds so that the subtitles arrive in time"));
    }

    // ------------------------------------------------------------------ a channel's own captions

    /// <summary>The caption track of this channel shows nothing (or only junk): its sound is listened to, and the track watched for words.</summary>
    private bool HearInsteadOfCaptions(string why)
    {
        if (_current is not { Channel: { } channel } item || !SpeechEngine.Ready || _emptyCaptions == channel.Key || SettingsService.Current.SpeechEngine == "online") return false;
        Log.Info("hearing: " + why);
        _emptyCaptions = channel.Key;
        StopPersian();
        PersianError = false;
        StartHearing(_persianGen, item);
        return true;
    }

    /// <summary>Words on the caption track of a channel that is being listened to: its own captions are better, and take over.</summary>
    private void CaptionWhileHearing(string? text)
    {
        if (!Hearing || _hearSoundOnly || string.IsNullOrWhiteSpace(text) || !TranslationSession.LooksLikeText(text) || ++_captionsWhileHearing < 3) return;
        if (SubtitleTracks.FirstOrDefault(t => t.IsSelected && t.IsText && !t.IsPersian) is not { } track) return;
        Log.Info("hearing: the channel's own captions have words, they take over");
        _emptyCaptions = null;
        _ = StartPersianAsync(userInitiated: false, track);
    }

    /// <summary>The viewer asked for the sound itself, whatever captions there are.</summary>
    private bool _hearSoundOnly;
}
