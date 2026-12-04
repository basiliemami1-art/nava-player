using System.Globalization;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using NavaPlayer.Services;

namespace NavaPlayer.Translation;

/// <summary>
/// Speech to text with Whisper on Groq's servers (the viewer's free Groq key): what is said in an audio
/// clip and exactly when. Nothing runs on this computer. It is the first choice for subtitles made
/// from a video's sound: its timing is measured, not estimated, and it leaves Gemini's small daily
/// quota alone. The words then go through the usual translation engines.
/// </summary>
public static class GroqSpeech
{
    private static readonly string Base = TextEngine.TestBase("NAVA_GROQ_BASE") ?? "https://api.groq.com/openai/v1/";
    // the full model first (the better one for languages other than English), then the faster one
    private static readonly string[] Models = { "whisper-large-v3", "whisper-large-v3-turbo" };
    private static int _model;

    /// <summary>A stretch of speech: seconds from the clip's start, and the words as spoken.</summary>
    public sealed record Heard(double Start, double End, string Text);

    public static bool HasKey => SettingsService.Current.GroqApiKey.Trim().Length > 0;
    /// <summary>Out of quota or refused until then (in memory: a restart tries again once).</summary>
    public static DateTime BlockedUntil { get; set; }
    public static bool Ready => HasKey && DateTime.UtcNow >= BlockedUntil;

    /// <summary>
    /// The speech in an audio clip (Opus in OGG). <paramref name="language"/>: the language found
    /// in an earlier clip of the same video ("en", "fa"), which keeps a quiet clip from being guessed
    /// wrong; null lets Whisper decide. Returns the lines and the language Whisper heard.
    /// </summary>
    public static async Task<(List<Heard> Lines, string? Language)> TranscribeAsync(byte[] audio, string? language, string? hint, CancellationToken ct,
        string fileName = "clip.ogg", string mime = "audio/ogg")
    {
        var key = SettingsService.Current.GroqApiKey.Trim();
        if (key.Length == 0) throw new GeminiException(GeminiErrorKind.MissingKey, L.T("کلید Groq وارد نشده است", "No Groq key has been entered"));
        for (int attempt = 0; ; attempt++)
        {
            var model = Models[Math.Min(_model, Models.Length - 1)];
            using var form = new MultipartFormDataContent();
            var file = new ByteArrayContent(audio);
            file.Headers.ContentType = new MediaTypeHeaderValue(mime);
            form.Add(file, Q("file"), Q(fileName));
            form.Add(new StringContent(model), Q("model"));
            form.Add(new StringContent("verbose_json"), Q("response_format"));
            form.Add(new StringContent("segment"), Q("timestamp_granularities[]"));
            form.Add(new StringContent("0"), Q("temperature"));
            if (language is { Length: > 0 }) form.Add(new StringContent(language), Q("language"));
            if (hint is { Length: > 0 }) form.Add(new StringContent(hint.Length > 200 ? hint[..200] : hint), Q("prompt"));
            using var req = new HttpRequestMessage(HttpMethod.Post, Base + "audio/transcriptions") { Content = form };
            req.Headers.Add("Authorization", "Bearer " + key);
            var (status, text, retry) = await TextEngine.SendAsync(req, "Whisper", ct, TimeSpan.FromSeconds(60));
            if (status == 429)
            {
                // the free allowance counts seconds of sound an hour and a day
                bool daily = Regex.IsMatch(text, @"per day|\(ASD\)|\(RPD\)|daily", RegexOptions.IgnoreCase);
                var rest = retry is { } r && r > TimeSpan.Zero ? r : TimeSpan.FromSeconds(30);
                if (!daily && rest <= TimeSpan.FromSeconds(20) && attempt < 2)
                {
                    await Task.Delay(rest, ct);
                    continue;
                }
                BlockedUntil = DateTime.UtcNow + (daily && rest < TimeSpan.FromMinutes(30) ? TimeSpan.FromHours(1) : rest);
                throw new GeminiException(GeminiErrorKind.QuotaExhausted,
                    daily ? L.T("سهمیهٔ امروز Whisper (Groq) تمام شد", "Today's Whisper (Groq) quota is used up") : L.T("سهمیهٔ این ساعت Whisper (Groq) پر شد", "This hour's Whisper (Groq) quota is full"), rest);
            }
            if (status is 401 or 403)
            {
                BlockedUntil = DateTime.UtcNow + TimeSpan.FromHours(6);
                throw new GeminiException(GeminiErrorKind.InvalidKey, L.T($"کلید Groq پذیرفته نشد (HTTP {status})", $"The Groq key wasn't accepted (HTTP {status})"));
            }
            if ((status == 404 || (status == 400 && text.Contains("model", StringComparison.OrdinalIgnoreCase))) && _model < Models.Length - 1)
            {
                Log.Info($"whisper: {model} is not on offer; trying {Models[_model + 1]}");
                _model++;
                continue;
            }
            if (status >= 500 && attempt < 1) { await Task.Delay(2000, ct); continue; }
            if (status != 200)
            {
                Log.Warn($"whisper: HTTP {status} {(text.Length > 200 ? text[..200] : text)}");
                throw new GeminiException(GeminiErrorKind.Network, $"Whisper (Groq): HTTP {status}");
            }
            JsonNode? data;
            try { data = JsonNode.Parse(text); }
            catch (System.Text.Json.JsonException) { throw new GeminiException(GeminiErrorKind.Other, L.T("پاسخ نامعتبر از Whisper", "Invalid reply from Whisper")); }
            var lines = new List<Heard>();
            if (data?["segments"] is JsonArray segments)
                foreach (var seg in segments.OfType<JsonObject>())
                {
                    double start = Number(seg["start"]), end = Number(seg["end"]);
                    var words = Regex.Replace(seg["text"]?.ToString() ?? "", @"\s+", " ").Trim();
                    if (words.Length == 0 || end <= start) continue;
                    // silence and music that Whisper "heard" as words
                    double noSpeech = Number(seg["no_speech_prob"]), logProb = Number(seg["avg_logprob"]), compression = Number(seg["compression_ratio"]);
                    if ((noSpeech > 0.6 && logProb < -0.7) || logProb < -1.4 || compression > 2.6 || Phantom.IsMatch(words)) continue;
                    lines.AddRange(Split(start, end, words));
                }
            return (lines, LanguageCode(data?["language"]?.ToString()));
        }
    }

    /// <summary>The key works for speech: a second of silence goes through (the settings page's test).</summary>
    public static async Task TestAsync(CancellationToken ct) => await TranscribeAsync(SilentWav(), "en", null, ct, "test.wav", "audio/wav");

    /// <summary>Field names in quotes: some servers do not read the bare form .NET writes.</summary>
    private static string Q(string name) => "\"" + name + "\"";

    private static double Number(JsonNode? n) =>
        n is JsonValue v && double.TryParse(v.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0;

    // lines Whisper writes over silence and music (from the subtitles and videos it learned from)
    private static readonly Regex Phantom = new(
        @"^[\s♪♫\W]*$|thanks? (?:you )?for watching|subtitles? by|subscribe to|amara\.org|www\.[a-z0-9-]+\.[a-z]{2,}|زیرنویس از|ترجمه و زیرنویس|موسیقی$|^\[?music\]?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>A long stretch as subtitle lines: cut at sentence ends (then commas), the time shared by length.</summary>
    internal static IEnumerable<Heard> Split(double start, double end, string text)
    {
        const int maxChars = 84;
        const double maxSeconds = 7;
        if (text.Length <= maxChars && end - start <= maxSeconds) { yield return new Heard(start, end, text); yield break; }
        int parts = Math.Max((int)Math.Ceiling(text.Length / (double)maxChars), (int)Math.Ceiling((end - start) / maxSeconds));
        var pieces = new List<string>();
        var rest = text;
        for (int p = parts; p > 1 && rest.Length > 0; p--)
        {
            int ideal = rest.Length / p;
            int cut = BestCut(rest, ideal);
            if (cut <= 0 || cut >= rest.Length) break;
            pieces.Add(rest[..cut].Trim());
            rest = rest[cut..].Trim();
        }
        if (rest.Length > 0) pieces.Add(rest);
        double total = pieces.Sum(p => p.Length), at = start;
        foreach (var piece in pieces)
        {
            double len = (end - start) * piece.Length / Math.Max(1, total);
            yield return new Heard(at, at + len, piece);
            at += len;
        }
    }

    /// <summary>The break nearest to <paramref name="ideal"/>: after a sentence end, else a comma, else a space.</summary>
    private static int BestCut(string s, int ideal)
    {
        int best = -1;
        double bestCost = double.MaxValue;
        for (int i = 1; i < s.Length - 1; i++)
        {
            if (s[i] != ' ') continue;
            char before = s[i - 1];
            double penalty = before is '.' or '?' or '!' or '؟' or '…' ? 0 : before is ',' or '،' or ';' or '؛' or ':' ? 8 : 20;
            double cost = Math.Abs(i - ideal) + penalty;
            if (cost < bestCost) { bestCost = cost; best = i; }
        }
        return best;
    }

    /// <summary>Whisper names the language in English ("english", "persian"): its two-letter code.</summary>
    internal static string? LanguageCode(string? name) => (name ?? "").Trim().ToLowerInvariant() switch
    {
        "" => null,
        "english" => "en", "persian" or "farsi" => "fa", "arabic" => "ar", "turkish" => "tr", "french" => "fr", "german" => "de",
        "spanish" => "es", "italian" => "it", "russian" => "ru", "japanese" => "ja", "korean" => "ko", "chinese" or "mandarin" => "zh",
        "hindi" => "hi", "portuguese" => "pt", "dutch" => "nl", "swedish" => "sv", "polish" => "pl", "ukrainian" => "uk", "urdu" => "ur",
        "kurdish" => "ku", "azerbaijani" => "az", "indonesian" => "id", "hebrew" => "he", "greek" => "el", "danish" => "da", "norwegian" => "no",
        var s when s.Length == 2 => s,
        _ => null,
    };

    /// <summary>One second of silence, 16 kHz mono 16-bit, as a WAV file.</summary>
    private static byte[] SilentWav()
    {
        const int rate = 16000, bytes = rate * 2;
        using var ms = new System.IO.MemoryStream();
        using var w = new System.IO.BinaryWriter(ms);
        w.Write("RIFF"u8); w.Write(36 + bytes); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(bytes); w.Write(new byte[bytes]);
        return ms.ToArray();
    }
}
