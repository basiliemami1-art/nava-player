using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using NavaPlayer.Library;
using NavaPlayer.Services;
using NavaPlayer.Subtitles;
using NavaPlayer.Translation;

namespace NavaPlayer.Playback;

/// <summary>
/// Subtitle tools around the Persian translation: the series' translation memory, the viewer's corrections,
/// translating again in another style, searching the dialogue, exporting bilingual subtitles (or a video with
/// them burned in), the reading-rules check, hearing-impaired cleanup, a subtitle delay kept per channel and
/// the language-learning word lookup.
/// </summary>
public sealed partial class PlayerViewModel
{
    // ------------------------------------------------------------ memory

    /// <summary>One memory per series (every episode shares it) or per film; a stream or video by its title.</summary>
    private string MemoryKey()
    {
        if (_parsed is { } p && p.Title.Length > 0) return p.Key;
        if (_current?.Channel is { } ch) return "channel:" + ch.Key;
        return "title:" + MediaNameParser.Normalize(Title);
    }

    private void AttachMemory(TranslationSession session)
    {
        try { session.UseMemory(SeriesMemory.ForTarget(MemoryKey(), _parsed?.Title ?? Title, session.Target)); }
        catch (Exception ex) { Log.Warn("translation memory: " + ex.Message); }
    }

    // ------------------------------------------------------------ corrections

    /// <summary>The translated line on screen now (null when there is none).</summary>
    public TranslationUnit? PersianLineOnScreen()
    {
        if (_session == null || !PersianOn) return null;
        return _session.UnitOnScreen((Mpv.GetDouble("time-pos") ?? Position) - SubDelay - SettingsService.Current.PersianDelay);
    }

    public void CorrectPersianLine(TranslationUnit unit, string fa)
    {
        var session = _session;
        if (session == null) return;
        int n = session.Correct(unit, fa);
        OnTimeForPersian(Mpv.GetDouble("time-pos") ?? Position, true);
        Osd?.Invoke("", n > 1
            ? L.T($"اصلاح شد — {Fa.Num(n)} خط یکسان هم عوض شد؛ از این به بعد همین شکل به کار می‌رود", $"Corrected — {Fa.Num(n)} identical lines changed too; this wording is used from now on")
            : L.T("اصلاح شد — ترجمه‌های بعدی (و قسمت‌های بعدی سریال) از آن پیروی می‌کنند", "Corrected — later translations (and later episodes of the series) follow it"));
    }

    // ------------------------------------------------------------ style

    public static readonly (string Id, string Label)[] TranslationStyles =
    {
        ("casual", L.T("خودمانی و محاوره‌ای", "Casual and conversational")),
        ("formal", L.T("رسمی", "Formal")),
        ("literary", L.T("ادبی و شیوا", "Literary and eloquent")),
        ("auto", L.T("خودکار (مثل گوینده)", "Auto (like the speaker)")),
    };

    public bool CanRestyle => _session is { IsLive: false } && GeminiTranslator.HasTextEngine && !GeminiTranslator.TextBlocked;

    public string CurrentTranslationStyle => _session?.Style ?? SettingsService.Current.TranslationStyle;

    /// <summary>Translate again in a style: the scene around now (a minute back, three ahead) or the whole film.</summary>
    public void RestylePersian(string style, bool sceneOnly)
    {
        var session = _session;
        if (session == null || session.IsLive)
        {
            Osd?.Invoke("", L.T("ترجمهٔ دوباره فقط برای فیلم و ویدیو با زیرنویس کامل ممکن است", "Retranslation only works for films and videos with complete subtitles"));
            return;
        }
        double t = Position - SubDelay - SettingsService.Current.PersianDelay;
        bool ok = sceneOnly ? session.Restyle(style, t - 60, t + 180) : session.Restyle(style);
        var label = TranslationStyles.FirstOrDefault(s => s.Id == style).Label ?? style;
        if (!ok)
        {
            Osd?.Invoke("", GeminiTranslator.HasTextEngine
                ? L.T("اکنون هیچ موتور هوش مصنوعی در دسترس نیست — ", "No AI engine is available right now — ") + GeminiTranslator.QuotaNote
                : L.T("برای ترجمهٔ دوباره، کلید رایگان Gemini (یا یک موتور پشتیبان) را در تنظیمات وارد کنید", "To retranslate, enter a free Gemini key (or a backup engine) in Settings"));
            return;
        }
        if (!sceneOnly && SettingsService.Current.TranslationStyle != style && style != "literary")
        {
            SettingsService.Current.TranslationStyle = style; // the next films start in it too
            SettingsService.Save(notify: false);
        }
        Osd?.Invoke("", L.T($"ترجمهٔ دوباره با لحن «{label}» — {(sceneOnly ? "این صحنه" : "کل فیلم")}؛ خط‌ها یکی‌یکی عوض می‌شوند", $"Retranslating in a “{label}” tone — {(sceneOnly ? "this scene" : "the whole film")}; lines change one by one"));
    }

    // ------------------------------------------------------------ dialogue search

    public sealed record DialogueLine(double Start, string Source, string? Fa);

    /// <summary>Every line of the film: the translation session's (original and Persian), else the selected track's.</summary>
    public async Task<List<DialogueLine>> DialogueLinesAsync()
    {
        if (_session is { } s)
            return s.TranscriptUntil(double.MaxValue).Select(u => new DialogueLine(u.Start + SubDelay + SettingsService.Current.PersianDelay, u.Source, u.Fa)).ToList();
        var cues = await ReadEditableSubtitlesAsync();
        return cues?.Select(c => new DialogueLine(c.Start + SubDelay, c.Text, null)).ToList() ?? new();
    }

    // ------------------------------------------------------------ export

    /// <summary>The session's lines as a bilingual SRT (Persian above, original below in italics) or ASS
    /// (Persian at the bottom in Vazirmatn, the original smaller just above it). Null when nothing is translated.</summary>
    public (string Text, int Count)? BuildBilingual(bool ass)
    {
        var units = _session?.Units?.ToList();
        if (units == null) return null;
        var done = units.Where(u => !string.IsNullOrWhiteSpace(u.Fa)).ToList();
        if (done.Count == 0) return null;
        if (!ass)
        {
            var cues = done.Select(u => new SubtitleCue(u.Start, Math.Max(u.End, u.Start + 0.8),
                u.Fa!.Trim() + "\n<i>" + u.Source.Replace('\n', ' ').Trim() + "</i>"));
            return (SubtitleParser.ToSrt(cues), done.Count);
        }
        var sb = new StringBuilder();
        sb.Append("[Script Info]\nTitle: ").Append(Title.Replace('\n', ' ')).Append("\nScriptType: v4.00+\nPlayResX: 1920\nPlayResY: 1080\nWrapStyle: 0\nScaledBorderAndShadow: yes\n\n");
        sb.Append("[V4+ Styles]\nFormat: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding\n");
        var font = TargetLanguage.Code switch
        {
            "zh-CN" => "Microsoft YaHei", "ja" => "Yu Gothic", "ko" => "Malgun Gothic",
            "hi" => "Nirmala UI", "ar" or "fa" or "ur" => "Vazirmatn", _ => "Segoe UI",
        };
        sb.Append($"Style: Fa,{font},64,&H00FFFFFF,&H00FFFFFF,&H00000000,&H80000000,-1,0,0,0,100,100,0,0,1,3.2,1.2,2,90,90,60,1\n");
        sb.Append("Style: Orig,Arial,42,&H00E6E6E6,&H00FFFFFF,&H00000000,&H80000000,0,-1,0,0,100,100,0,0,1,2.4,1,2,90,90,175,1\n\n");
        sb.Append("[Events]\nFormat: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text\n");
        foreach (var u in done)
        {
            double end = Math.Max(u.End, u.Start + 0.8);
            var fa = SubtitleQuality.AssText(u.Fa!.Trim());
            var faLines = fa.Split("\\N").Length;
            // the original sits above the Persian, higher when the Persian takes two lines
            int origMargin = 60 + 78 * Math.Max(1, faLines) + 12;
            sb.Append("Dialogue: 0,").Append(SubtitleQuality.ToAssTime(u.Start)).Append(',').Append(SubtitleQuality.ToAssTime(end)).Append(",Fa,,0,0,0,,").Append(fa).Append('\n');
            sb.Append("Dialogue: 0,").Append(SubtitleQuality.ToAssTime(u.Start)).Append(',').Append(SubtitleQuality.ToAssTime(end)).Append(",Orig,,0,0,")
              .Append(origMargin).Append(",,").Append(SubtitleQuality.AssText(u.Source.Replace('\n', ' ').Trim())).Append('\n');
        }
        return (sb.ToString(), done.Count);
    }

    /// <summary>Where the picture and sound can be read for a burned-in copy (null: a live stream or nothing readable).</summary>
    public (string Video, string? Audio, IReadOnlyDictionary<string, string>? Headers)? BurnSource()
    {
        var item = _current;
        if (item == null || IsLive || Duration <= 0 || item.Channel != null) return null;
        if (item.Kind == MediaKind.File) return File.Exists(item.Source) ? (item.Source, null, null) : null;
        if (item.Resolved is { } r && !string.IsNullOrEmpty(r.VideoUrl) && !r.VideoUrl.StartsWith("edl://", StringComparison.Ordinal))
            return (r.VideoUrl, string.IsNullOrEmpty(r.AudioUrl) ? null : r.AudioUrl, r.Headers);
        return null;
    }

    public long? BurnAudioTrack() => _current?.Kind == MediaKind.File ? SpeechAudioTrack() : null;

    // ------------------------------------------------------------ reading rules

    /// <summary>Checks the selected subtitle track and, when asked, applies the repaired copy. Returns the report text.</summary>
    public async Task<string> FixSubtitleQualityAsync(bool apply)
    {
        var src = _current?.Source;
        var cues = await ReadEditableSubtitlesAsync();
        if (src == null || cues is not { Count: > 0 }) return L.T("زیرنویس متنی قابل خواندن انتخاب نشده است (برای زیرنویس داخل فایل یا یک فایل SRT/ASS کار می‌کند).", "Text subtitles aren't selected — choose a readable one (works for subtitles inside the file or an SRT/ASS file).");
        if (SettingsService.Current.SubtitleCleanSdh) cues = SdhCleaner.Clean(cues);
        var before = SubtitleQuality.Analyze(cues);
        if (!apply || before.Issues == 0) return before.Summary();
        var fixedCues = SubtitleQuality.Fix(cues);
        var after = SubtitleQuality.Analyze(fixedCues);
        await ApplyEditedSubtitlesAsync(src, fixedCues);
        return L.T($"اصلاح شد: {Fa.Num(before.Issues)} مورد ← {Fa.Num(after.Issues)} مورد باقی‌مانده", $"Fixed: {Fa.Num(before.Issues)} issues → {Fa.Num(after.Issues)} left") +
               (after.Issues > 0 ? L.T(" (خط‌هایی که بدون تغییر متن یا هم‌پوشانی با خط بعد درست نمی‌شوند)", " (lines that can't be fixed without changing the text or overlapping the next line)") : " ✓");
    }

    // ------------------------------------------------------------ hearing-impaired cleanup

    public void SetCleanSdh(bool on)
    {
        var s = SettingsService.Current;
        if (s.SubtitleCleanSdh == on) return;
        s.SubtitleCleanSdh = on;
        SettingsService.Save(notify: false);
        Mpv.SetFlag("sub-filter-sdh", on);
        Mpv.SetFlag("sub-filter-sdh-harder", on);
        Osd?.Invoke("", on ? L.T("توضیحات صدا و نام گوینده‌ها ([موسیقی]، (آه می‌کشد)، JOHN:) از زیرنویس حذف می‌شوند", "Sound descriptions and speaker names ([music], (sighs), JOHN:) are removed from the subtitles") : L.T("توضیحات صدا در زیرنویس نمایش داده می‌شوند", "Sound descriptions are shown in the subtitles"));
        if (PersianOn && _session is { IsLive: false }) _ = StartPersianAsync(userInitiated: true);
    }

    // ------------------------------------------------------------ per-channel delay

    /// <summary>A channel's own subtitle delay (its captions run early or late on that channel only), restored on tune.</summary>
    private void RememberChannelSubDelay(double seconds)
    {
        if (_current?.Channel is not { } ch) return;
        var map = SettingsService.Current.IptvSubDelay;
        bool had = map.TryGetValue(ch.Key, out var old);
        if (Math.Abs(seconds) < 0.001) { if (!had) return; map.Remove(ch.Key); }
        else { if (had && Math.Abs(old - seconds) < 0.001) return; map[ch.Key] = Math.Round(seconds, 3); }
        SettingsService.Save(notify: false);
    }

    private void RestoreChannelSubDelay()
    {
        if (_current?.Channel is not { } ch || Math.Abs(SubDelay) > 0.001) return;
        if (!SettingsService.Current.IptvSubDelay.TryGetValue(ch.Key, out var d) || Math.Abs(d) < 0.001) return;
        SubDelay = d;
        Mpv.SetDouble("sub-delay", d);
        Log.Info($"channel subtitle delay: {d:0.###}s");
    }

    // ------------------------------------------------------------ learning mode

    public sealed record WordInfo(string Word, string Ipa, string Pos, string Fa, string Note, string Example);

    public sealed class VocabEntry
    {
        public string Word { get; set; } = "";
        public string Ipa { get; set; } = "";
        public string Fa { get; set; } = "";
        public string Note { get; set; } = "";
        public string Sentence { get; set; } = "";
        public string Source { get; set; } = "";
        public double Time { get; set; }
        public DateTime Added { get; set; }
    }

    private static string VocabFile => Path.Combine(AppPaths.DataDir, "vocabulary.json");
    private static readonly Dictionary<string, WordInfo> WordCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The word's meaning in this sentence, pronunciation and a note, from the AI engines (one short request).</summary>
    public async Task<WordInfo?> LookupWordAsync(string word, string sentence, CancellationToken ct)
    {
        var key = word + "|" + sentence + TargetLanguage.CacheSuffix;
        lock (WordCache) if (WordCache.TryGetValue(key, out var hit)) return hit;
        string sys, user;
        if (TargetLanguage.IsFa)
        {
            sys = "You are an English–Persian dictionary for language learners watching a film. Answer only with the requested JSON.";
            user = "Word: " + word + "\nSentence it appears in: " + sentence.Replace('\n', ' ') + "\n\n" +
                   "Respond with a single json object: {\"word\":\"dictionary form\",\"ipa\":\"/IPA/\",\"pos\":\"part of speech in Persian (اسم، فعل، صفت…)\"," +
                   "\"fa\":\"the Persian meaning that fits THIS sentence (one to four words)\",\"note\":\"one short Persian note: other common meanings, or the idiom/phrasal verb it is part of here\"," +
                   "\"example\":\"one short, simple English example sentence\"}";
        }
        else
        {
            // the meaning in the viewer's language; with English itself, a simple learner's definition
            var lang = TargetLanguage.Name;
            bool en = TargetLanguage.Code == "en";
            sys = (en ? "You are a learner's English dictionary" : $"You are an English–{lang} dictionary") +
                  " for language learners watching a film. Answer only with the requested JSON.";
            user = "Word: " + word + "\nSentence it appears in: " + sentence.Replace('\n', ' ') + "\n\n" +
                   $"Respond with a single json object: {{\"word\":\"dictionary form\",\"ipa\":\"/IPA/\",\"pos\":\"part of speech in {lang}\"," +
                   (en ? "\"fa\":\"a short, simple definition that fits THIS sentence (at most eight words)\","
                       : $"\"fa\":\"the {lang} meaning that fits THIS sentence (one to four words)\",") +
                   $"\"note\":\"one short note in {lang}: other common meanings, or the idiom/phrasal verb it is part of here\"," +
                   "\"example\":\"one short, simple English example sentence\"}";
        }
        var schema = new JsonObject
        {
            ["type"] = "OBJECT",
            ["properties"] = new JsonObject
            {
                ["word"] = new JsonObject { ["type"] = "STRING" },
                ["ipa"] = new JsonObject { ["type"] = "STRING" },
                ["pos"] = new JsonObject { ["type"] = "STRING" },
                ["fa"] = new JsonObject { ["type"] = "STRING" },
                ["note"] = new JsonObject { ["type"] = "STRING" },
                ["example"] = new JsonObject { ["type"] = "STRING" },
            },
            ["required"] = new JsonArray("word", "ipa", "pos", "fa", "note", "example"),
        };
        if (await GeminiTranslator.CallTextAsync(sys, user, schema, ct) is not JsonObject o) return null;
        string F(string k) => o[k]?.ToString().Trim() ?? "";
        var info = new WordInfo(F("word").Length > 0 ? F("word") : word, F("ipa"), F("pos"), TargetLanguage.Normalize(F("fa")), TargetLanguage.Normalize(F("note")), F("example"));
        lock (WordCache) WordCache[key] = info;
        return info;
    }

    public static List<VocabEntry> LoadVocabulary()
    {
        try { return File.Exists(VocabFile) ? JsonSerializer.Deserialize<List<VocabEntry>>(File.ReadAllText(VocabFile)) ?? new() : new(); }
        catch (Exception ex) { Log.Warn("vocabulary load failed: " + ex.Message); return new(); }
    }

    public static void SaveVocabulary(List<VocabEntry> list)
    {
        try { File.WriteAllText(VocabFile, JsonSerializer.Serialize(list, new JsonSerializerOptions { WriteIndented = true })); }
        catch (Exception ex) { Log.Warn("vocabulary save failed: " + ex.Message); }
    }

    /// <summary>Keeps a looked-up word in the word list (once per word), with the sentence and the moment it came from.</summary>
    public bool SaveWord(WordInfo info, string sentence)
    {
        var list = LoadVocabulary();
        if (list.Any(v => string.Equals(v.Word, info.Word, StringComparison.OrdinalIgnoreCase))) return false;
        list.Add(new VocabEntry
        {
            Word = info.Word, Ipa = info.Ipa, Fa = info.Fa, Note = info.Note, Sentence = sentence.Replace('\n', ' '),
            Source = _parsed?.Title ?? Title, Time = Position, Added = DateTime.Now,
        });
        SaveVocabulary(list);
        return true;
    }

    private System.Windows.Media.MediaPlayer? _wordPlayer;

    /// <summary>Says the word with a natural English voice (Edge's online voices, nothing installed).</summary>
    public async Task SpeakWordAsync(string text, CancellationToken ct)
    {
        try
        {
            var clip = await NeuralVoice.SynthesizeAsync(text, "en-US-AriaNeural", -10, ct);
            if (clip == null) return;
            var file = Path.Combine(Path.GetTempPath(), "nava-word.mp3");
            await File.WriteAllBytesAsync(file, clip.Mp3, ct);
            _ui.Invoke(() =>
            {
                _wordPlayer ??= new System.Windows.Media.MediaPlayer();
                _wordPlayer.Close();
                _wordPlayer.Open(new Uri(file));
                _wordPlayer.Volume = Math.Clamp(Volume / 100.0, 0.3, 1);
                _wordPlayer.Play();
            });
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Log.Info("word voice: " + ex.Message); }
    }

    public bool LearningMode
    {
        get => SettingsService.Current.LearningMode;
        set
        {
            if (SettingsService.Current.LearningMode == value) return;
            SettingsService.Current.LearningMode = value;
            SettingsService.Save(notify: false);
            OnPropertyChanged();
            if (_session != null) OnTimeForPersian(Mpv.GetDouble("time-pos") ?? Position, true);
            Osd?.Invoke("", value ? L.T("حالت یادگیری زبان: روی هر کلمهٔ انگلیسی کلیک کنید تا معنی و تلفظش را ببینید", "Language-learning mode: click any English word to see its meaning and pronunciation") : L.T("حالت یادگیری زبان خاموش", "Language-learning mode off"));
        }
    }
}
