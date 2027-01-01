using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using NavaPlayer.Services;

namespace NavaPlayer.Translation;

/// <summary>
/// The engines that write natural Persian, tried in order: Gemini Helium, then Gemini Flash and Gemma (the same
/// Google key, each with a quota of its own; Gemma's is about a hundred times larger), then Groq (a free key of
/// its own) and Cerebras (paid credit only since 2026). Helium can also be a mere helper (the HeliumMode
/// setting). When one runs out for the day or refuses, the next one carries on; Google's machine translation
/// only comes in when none is left. Nothing runs on this computer: each is a web request.
/// </summary>
public abstract class TextEngine
{
    /// <summary>"helium", "gemini", "gemma", "groq", "cerebras".</summary>
    public abstract string Id { get; }
    /// <summary>Shown in the status line ("ترجمه با Gemma…").</summary>
    public abstract string Label { get; }
    public abstract bool HasKey { get; }
    /// <summary>Lines per request (small free context windows and per-minute token limits).</summary>
    public abstract int MaxBatch { get; }
    /// <summary>Out of quota, refused or unreachable until then (in memory: a restart tries again once).</summary>
    public DateTime BlockedUntil { get; set; }
    public virtual bool Ready => HasKey && DateTime.UtcNow >= BlockedUntil;

    /// <summary>One request: the instructions, the text, and the JSON shape wanted (Gemini's schema form).</summary>
    public abstract Task<JsonNode?> CallAsync(string system, string user, JsonObject schema, CancellationToken ct);

    /// <summary>A failure that sends the work to the next engine: how long this one rests.</summary>
    public virtual void Rest(GeminiException ex)
    {
        var rest = ex.Kind switch
        {
            GeminiErrorKind.QuotaExhausted => ex.RetryAfter ?? TimeSpan.FromHours(1),
            GeminiErrorKind.InvalidKey or GeminiErrorKind.MissingKey => TimeSpan.FromHours(6),
            GeminiErrorKind.Unavailable => TimeSpan.FromMinutes(30),
            GeminiErrorKind.RateLimited => ex.RetryAfter is { } r && r > TimeSpan.FromSeconds(20) ? r : TimeSpan.FromSeconds(20),
            _ => TimeSpan.FromMinutes(2),
        };
        BlockedUntil = DateTime.UtcNow + rest;
    }

    // ------------------------------------------------------------------ the chain

    public static readonly TextEngine Helium = new HeliumEngine();
    public static readonly TextEngine Gemini = new GeminiEngine();
    public static readonly TextEngine Gemma = new GemmaEngine();
    // Cerebras: no free allowance since mid-2026 (a one-time trial credit, then pay as you go): last in the chain
    public static readonly TextEngine Cerebras = new OpenAiEngine("cerebras", "Cerebras", "https://api.cerebras.ai/v1/",
        () => SettingsService.Current.CerebrasApiKey,
        new[] { "qwen-3-235b-a22b-instruct", "gpt-oss-120b", "qwen-3", "llama-4-maverick", "llama-3.3-70b" });
    // Groq's free tier (late 2026): gpt-oss-120b/20b and Qwen 3.8 27B, 30 requests a minute and 1000 a day each
    public static readonly TextEngine Groq = new OpenAiEngine("groq", "Groq", "https://api.groq.com/openai/v1/",
        () => SettingsService.Current.GroqApiKey,
        new[] { "gpt-oss-120b", "qwen3.8", "kimi-k2-instruct", "llama-4-maverick", "qwen3", "llama-3.3-70b", "gpt-oss-20b" });

    /// <summary>Every engine, whether or not the chain uses it now (tests, the settings page).</summary>
    public static IReadOnlyList<TextEngine> All { get; } = new[] { Helium, Gemini, Gemma, Groq, Cerebras };

    private static readonly TextEngine[] HeliumFirst = { Helium, Gemini, Gemma, Groq, Cerebras };
    private static readonly TextEngine[] HeliumLate = { Gemini, Gemma, Groq, Helium, Cerebras };
    private static readonly TextEngine[] NoHelium = { Gemini, Gemma, Groq, Cerebras };

    /// <summary>The order the engines are tried in now (Helium's place follows the setting).</summary>
    public static IReadOnlyList<TextEngine> Chain => ChainFor(SettingsService.Current.HeliumMode);

    /// <summary>Helium writes every line (Flash carries on when its quota is used up).</summary>
    public static bool HeliumLeads => Chain[0] == Helium;

    internal static IReadOnlyList<TextEngine> ChainFor(string? heliumMode) => heliumMode switch
    {
        "assist" => HeliumLate,
        "off" => NoHelium,
        _ => HeliumFirst,
    };

    internal static string? TestBase(string variable) =>
        MainWindow.IsTestMode && Environment.GetEnvironmentVariable(variable) is { Length: > 0 } test ? test : null;

    /// <summary>Pacific midnight: when Google's free daily quotas reset.</summary>
    internal static DateTime NextPacificMidnight()
    {
        try
        {
            var tz = TimeZoneInfo.FindSystemTimeZoneById("Pacific Standard Time");
            var today = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, tz).Date;
            return TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(today.AddDays(1), DateTimeKind.Unspecified), tz);
        }
        catch (TimeZoneNotFoundException) { return DateTime.UtcNow.AddHours(12); }
    }

    internal static async Task<(int Status, string Body, TimeSpan? RetryAfter)> SendAsync(HttpRequestMessage req, string label, CancellationToken ct, TimeSpan? limit = null)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(limit ?? TimeSpan.FromSeconds(75));
            using var res = await Net.Client.SendAsync(req, timeout.Token);
            TimeSpan? retry = res.Headers.RetryAfter?.Delta;
            if (retry == null && res.Headers.TryGetValues("retry-after", out var ra) && double.TryParse(ra.FirstOrDefault(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var sec))
                retry = TimeSpan.FromSeconds(sec);
            return ((int)res.StatusCode, await res.Content.ReadAsStringAsync(ct), retry);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new GeminiException(GeminiErrorKind.Network, L.T($"پاسخ {label} بیش از حد طول کشید", $"{label} took too long to reply"));
        }
        catch (HttpRequestException ex)
        {
            throw new GeminiException(GeminiErrorKind.Network, L.T($"اتصال به {label} ناموفق بود. ", $"Connecting to {label} failed. ") + ex.Message);
        }
    }

    internal static JsonNode? ParseJson(string raw, string label)
    {
        var t = Regex.Replace(raw.Trim(), @"<think>[\s\S]*?</think>", "", RegexOptions.IgnoreCase).Trim();
        t = Regex.Replace(t, @"^```(?:json)?\s*|\s*```$", "", RegexOptions.IgnoreCase).Trim();
        try { return JsonNode.Parse(t); }
        catch
        {
            int s = t.IndexOfAny(new[] { '{', '[' });
            int e = Math.Max(t.LastIndexOf('}'), t.LastIndexOf(']'));
            if (s >= 0 && e > s)
            {
                try { return JsonNode.Parse(t[s..(e + 1)]); } catch { /* fall through */ }
            }
            // an answer wrapped in the model's own notes (its reasoning, a sentence before or after):
            // the last whole JSON value in the text is the answer
            if (LastJson(t) is { } found) return found;
            throw new GeminiException(GeminiErrorKind.Other, L.T($"پاسخ {label} JSON معتبر نبود", $"{label}'s reply wasn't valid JSON"));
        }
    }

    /// <summary>The last complete JSON object or array inside a text (braces inside strings do not count).</summary>
    internal static JsonNode? LastJson(string t)
    {
        JsonNode? best = null;
        for (int i = 0; i < t.Length; i++)
        {
            char open = t[i];
            if (open != '{' && open != '[') continue;
            int depth = 0;
            bool inString = false;
            for (int j = i; j < t.Length; j++)
            {
                char c = t[j];
                if (inString)
                {
                    if (c == '\\') j++;
                    else if (c == '"') inString = false;
                    continue;
                }
                if (c == '"') inString = true;
                else if (c is '{' or '[') depth++;
                else if (c is '}' or ']' && --depth == 0)
                {
                    try
                    {
                        if (JsonNode.Parse(t[i..(j + 1)]) is { } node && (node is JsonObject { Count: > 0 } || node is JsonArray { Count: > 0 }))
                        {
                            best = node;
                            i = j; // the next candidate starts after this one
                        }
                    }
                    catch (System.Text.Json.JsonException) { /* not JSON: a brace in plain words */ }
                    break;
                }
            }
        }
        return best;
    }

    /// <summary>The JSON shape in words, for engines without Gemini's schema support.</summary>
    internal static string ShapeHint(JsonObject schema) => "Reply with one JSON object only (no markdown), shaped like this schema: " + schema.ToJsonString();
}

/// <summary>Gemini Flash (the newest stable one Google lists): the existing transport in <see cref="GeminiTranslator"/>.</summary>
internal sealed class GeminiEngine : TextEngine
{
    public override string Id => "gemini";
    public override string Label => ModelCatalog.GeminiLabel;
    public override bool HasKey => SettingsService.Current.GeminiApiKey.Trim().Length > 0;
    public override int MaxBatch => 64;
    public override bool Ready => base.Ready && !GeminiTranslator.IsBlocked;
    public override Task<JsonNode?> CallAsync(string system, string user, JsonObject schema, CancellationToken ct) =>
        GeminiTranslator.CallGeminiAsync(system, user, schema, ct);
    public override void Rest(GeminiException ex)
    {
        if (ex.Kind == GeminiErrorKind.QuotaExhausted) return; // GeminiTranslator keeps that one (saved across restarts)
        base.Rest(ex);
    }
}

/// <summary>
/// Gemini Helium on the same key and transport as Flash: it writes every line, or (as a helper) the glossary that
/// steers a whole video and the lines another engine left out. Google does not publish its free daily quota;
/// a used-up one rests only this engine until Pacific midnight, and a full minute hands over at once.
/// </summary>
internal sealed class HeliumEngine : TextEngine
{
    public override string Id => "helium";
    public override string Label => ModelCatalog.HeliumLabel;
    public override bool HasKey => SettingsService.Current.HeliumMode != "off" && SettingsService.Current.GeminiApiKey.Trim().Length > 0;
    public override int MaxBatch => 64; // fewer, larger requests: the quota counts requests
    public override Task<JsonNode?> CallAsync(string system, string user, JsonObject schema, CancellationToken ct) =>
        GeminiTranslator.CallHeliumAsync(system, user, schema, ct);
    public override void Rest(GeminiException ex)
    {
        bool wasReady = Ready;
        base.Rest(ex);
        if (wasReady && ex.Kind == GeminiErrorKind.QuotaExhausted && HeliumLeads) GeminiTranslator.TellQuotaOut(Label);
        // not offered to this key or region, or retired: ask again much later
        if (ex.Kind == GeminiErrorKind.Unavailable) BlockedUntil = DateTime.UtcNow + (ex.RetryAfter ?? TimeSpan.FromHours(12));
    }
}

/// <summary>
/// Gemma on the Gemini API: the same free key, its own (much larger) daily quota. It takes no separate system
/// instructions and no JSON mode: both go into the message, and the answer is read as JSON from the text.
/// Google's Gemma servers often answer "500 Internal error" or not at all, one model at a time: a model that
/// fails rests for ten minutes and the next one (the list comes from Google) answers the same request.
/// </summary>
internal sealed class GemmaEngine : TextEngine
{
    // automated test runs (NAVA_TEST=1) may point at a local stand-in
    private static readonly string Base = TestBase("NAVA_GEMMA_BASE") ?? "https://generativelanguage.googleapis.com/v1beta/";
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(45);
    private readonly Dictionary<string, DateTime> _resting = new();
    private string? _last;

    public override string Id => "gemma";
    public override string Label => "Gemma";
    public override bool HasKey => SettingsService.Current.GeminiApiKey.Trim().Length > 0;
    public override int MaxBatch => 16;

    public override async Task<JsonNode?> CallAsync(string system, string user, JsonObject schema, CancellationToken ct)
    {
        var key = SettingsService.Current.GeminiApiKey.Trim();
        ModelCatalog.RefreshSoon();
        var all = ModelCatalog.Gemma;
        List<string> models;
        lock (_resting) models = all.Where(m => !_resting.TryGetValue(m, out var until) || DateTime.UtcNow >= until).ToList();
        if (models.Count == 0) models = all.Take(1).ToList(); // all resting: the best one gets another try
        GeminiException? failure = null;
        foreach (var model in models)
        {
            try
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var answer = await CallModelAsync(model, key, system, user, schema, ct);
                if (_last != model || sw.Elapsed > TimeSpan.FromSeconds(20))
                    Log.Info($"gemma: {model} answered in {sw.Elapsed.TotalSeconds:0.0} s");
                _last = model;
                return answer;
            }
            catch (GeminiException ex) when (ex.Kind is GeminiErrorKind.Network or GeminiErrorKind.Other or GeminiErrorKind.Unavailable && !ex.Message.StartsWith(L.T("اتصال", "Connecting"), StringComparison.Ordinal))
            {
                // this model's server is the trouble (500, no answer in time, a broken answer): the next model
                failure = ex;
                lock (_resting) _resting[model] = DateTime.UtcNow + TimeSpan.FromMinutes(10);
                Log.Info($"gemma: {model} — {ex.Message}; it rests for 10 minutes");
            }
        }
        throw failure ?? new GeminiException(GeminiErrorKind.Unavailable, L.T("Gemma در دسترس نیست", "Gemma isn't available"));
    }

    private static async Task<JsonNode?> CallModelAsync(string model, string key, string system, string user, JsonObject schema, CancellationToken ct)
    {
        var body = new JsonObject
        {
            ["contents"] = new JsonArray(new JsonObject
            {
                ["role"] = "user",
                ["parts"] = new JsonArray(new JsonObject { ["text"] = system + "\n\n" + ShapeHint(schema) + "\n\n" + user }),
            }),
            ["generationConfig"] = new JsonObject { ["temperature"] = 0.3, ["maxOutputTokens"] = 8192 },
        }.ToJsonString();
        for (int attempt = 0; ; attempt++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, Base + "models/" + model + ":generateContent")
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
            req.Headers.Add("x-goog-api-key", key);
            var (status, text, retry) = await SendAsync(req, "Gemma", ct, Limit);
            if (status == 429)
            {
                bool daily = text.Contains("PerDay", StringComparison.OrdinalIgnoreCase);
                var wait = Regex.Match(text, @"""retryDelay""\s*:\s*""(\d+(?:\.\d+)?)s""") is { Success: true } m
                    ? TimeSpan.FromSeconds(double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)) : retry;
                if (daily) throw new GeminiException(GeminiErrorKind.QuotaExhausted, L.T("سهمیهٔ امروز Gemma تمام شد", "Today's Gemma quota is used up"), NextPacificMidnight() - DateTime.UtcNow);
                if (attempt < 2 && (wait ?? TimeSpan.FromSeconds(5)) <= TimeSpan.FromSeconds(30))
                {
                    await Task.Delay(wait ?? TimeSpan.FromSeconds(5 << attempt), ct);
                    continue;
                }
                throw new GeminiException(GeminiErrorKind.RateLimited, L.T("سقف دقیقه‌ای Gemma پر شد", "Gemma's per-minute limit is full"), wait);
            }
            if (status == 404) throw new GeminiException(GeminiErrorKind.Unavailable, L.T($"مدل {model} در دسترس نیست", $"Model {model} isn't available"));
            if (status is 400 or 401 or 403)
            {
                Log.Warn($"gemma: HTTP {status} {Brief(text)}");
                throw new GeminiException(GeminiErrorKind.InvalidKey, L.T($"Gemma درخواست را نپذیرفت (HTTP {status})", $"Gemma didn't accept the request (HTTP {status})"));
            }
            if (status != 200)
            {
                // Google's own words for a server fault go to the log (they never hold the key)
                Log.Info($"gemma: {model} HTTP {status} {Brief(text)}");
                throw new GeminiException(GeminiErrorKind.Network, $"Gemma: HTTP {status}");
            }
            JsonNode? data;
            try { data = JsonNode.Parse(text); }
            catch (System.Text.Json.JsonException) { throw new GeminiException(GeminiErrorKind.Other, L.T("پاسخ نامعتبر از Gemma", "Invalid reply from Gemma")); }
            var cand = data?["candidates"]?[0];
            var raw = new StringBuilder();
            if (cand?["content"]?["parts"] is JsonArray parts)
                foreach (var p in parts)
                    // the model's reasoning comes as parts of its own: only the answer is read
                    if (p?["thought"]?.GetValue<bool>() != true && p?["text"] is JsonValue v) raw.Append(v.ToString());
            if (raw.Length == 0)
                throw new GeminiException(GeminiErrorKind.Other, L.T("پاسخ خالی از Gemma ", "Empty reply from Gemma ") + (cand?["finishReason"]?.ToString() ?? ""));
            return ParseJson(Unthink(raw.ToString()), "Gemma");
        }
    }

    /// <summary>Gemma 4 can write its reasoning into the text itself, between channel marks: that is not the answer.</summary>
    internal static string Unthink(string raw)
    {
        var t = Regex.Replace(raw, @"<\|channel\|?>\s*(?:thought|analysis|thinking)[\s\S]*?<\|?channel\|>", "", RegexOptions.IgnoreCase);
        t = Regex.Replace(t, @"<\|?(?:think|thought)\|?>[\s\S]*?<\|?/?(?:think|thought)\|?>", "", RegexOptions.IgnoreCase);
        return t.Trim();
    }

    private static string Brief(string text)
    {
        try
        {
            if (JsonNode.Parse(text)?["error"]?["message"]?.ToString() is { Length: > 0 } msg) text = msg;
        }
        catch (System.Text.Json.JsonException) { /* not JSON */ }
        text = Regex.Replace(text, @"\s+", " ").Trim();
        return text.Length > 200 ? text[..200] : text;
    }
}

/// <summary>Groq and Cerebras: OpenAI-style chat with a key of their own; the best model on offer for Persian is used.</summary>
internal sealed class OpenAiEngine : TextEngine
{
    private readonly string _id, _label, _base;
    private readonly Func<string> _key;
    private readonly string[] _preferred;
    /// <summary>The models wanted, best for Persian first.</summary>
    internal IReadOnlyList<string> Preferred => _preferred;
    private string? _model;
    private bool _noJsonMode;

    public OpenAiEngine(string id, string label, string baseUrl, Func<string> key, string[] preferred)
    {
        _id = id; _label = label; _base = TestBase("NAVA_" + id.ToUpperInvariant() + "_BASE") ?? baseUrl; _key = key; _preferred = preferred;
    }

    public override string Id => _id;
    public override string Label => _label;
    public override bool HasKey => _key().Trim().Length > 0;
    public override int MaxBatch => 10;

    public override async Task<JsonNode?> CallAsync(string system, string user, JsonObject schema, CancellationToken ct)
    {
        var key = _key().Trim();
        var model = _model ??= await PickModelAsync(key, ct);
        for (int attempt = 0; ; attempt++)
        {
            var body = new JsonObject
            {
                ["model"] = model,
                ["messages"] = new JsonArray(
                    new JsonObject { ["role"] = "system", ["content"] = system + "\n\n" + ShapeHint(schema) },
                    new JsonObject { ["role"] = "user", ["content"] = user }),
                ["temperature"] = 0.3,
                ["max_completion_tokens"] = 6000,
            };
            if (!_noJsonMode) body["response_format"] = new JsonObject { ["type"] = "json_object" };
            if (model.Contains("gpt-oss", StringComparison.Ordinal)) body["reasoning_effort"] = "low";
            using var req = new HttpRequestMessage(HttpMethod.Post, _base + "chat/completions")
            {
                Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
            };
            req.Headers.Add("Authorization", "Bearer " + key);
            var (status, text, retry) = await SendAsync(req, _label, ct);
            if (status == 429)
            {
                bool daily = Regex.IsMatch(text, @"per day|tokens per day|requests per day|daily", RegexOptions.IgnoreCase);
                if (daily || retry > TimeSpan.FromSeconds(60))
                    throw new GeminiException(GeminiErrorKind.QuotaExhausted, L.T($"سهمیهٔ امروز {_label} تمام شد", $"Today's {_label} quota is used up"), retry is { } r && r > TimeSpan.FromMinutes(5) ? r : TimeSpan.FromHours(1));
                if (attempt < 2)
                {
                    await Task.Delay(retry ?? TimeSpan.FromSeconds(4 << attempt), ct);
                    continue;
                }
                throw new GeminiException(GeminiErrorKind.RateLimited, L.T($"سقف دقیقه‌ای {_label} پر شد", $"{_label}'s per-minute limit is full"), retry);
            }
            if (status == 400 && !_noJsonMode && text.Contains("response_format", StringComparison.OrdinalIgnoreCase))
            {
                _noJsonMode = true; // this model has no JSON mode: the shape is asked for in words only
                continue;
            }
            if (status == 404 || (status == 400 && text.Contains("model", StringComparison.OrdinalIgnoreCase) && text.Contains("not", StringComparison.OrdinalIgnoreCase)))
            {
                _model = null;
                throw new GeminiException(GeminiErrorKind.Unavailable, L.T($"مدل {model} در {_label} در دسترس نیست", $"Model {model} isn't available on {_label}"));
            }
            if (status is 401 or 403) throw new GeminiException(GeminiErrorKind.InvalidKey, L.T($"کلید {_label} پذیرفته نشد (HTTP {status})", $"The {_label} key wasn't accepted (HTTP {status})"));
            if (status >= 500 && attempt < 1) { await Task.Delay(2000, ct); continue; }
            if (status != 200)
            {
                Log.Warn($"{_id}: HTTP {status} {(text.Length > 300 ? text[..300] : text)}");
                throw new GeminiException(GeminiErrorKind.Other, $"{_label}: HTTP {status}");
            }
            var content = JsonNode.Parse(text)?["choices"]?[0]?["message"]?["content"]?.ToString() ?? "";
            if (content.Length == 0) throw new GeminiException(GeminiErrorKind.Other, L.T($"پاسخ خالی از {_label}", $"Empty reply from {_label}"));
            return ParseJson(content, _label);
        }
    }

    private async Task<string> PickModelAsync(string key, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, _base + "models");
        req.Headers.Add("Authorization", "Bearer " + key);
        var (status, text, _) = await SendAsync(req, _label, ct);
        if (status is 401 or 403) throw new GeminiException(GeminiErrorKind.InvalidKey, L.T($"کلید {_label} پذیرفته نشد (HTTP {status})", $"The {_label} key wasn't accepted (HTTP {status})"));
        var ids = status == 200 && JsonNode.Parse(text)?["data"] is JsonArray data
            ? data.OfType<JsonObject>().Select(m => m["id"]?.ToString() ?? "").Where(i => i.Length > 0).ToList()
            : new List<string>();
        if (ids.Count == 0) throw new GeminiException(GeminiErrorKind.Unavailable, L.T($"فهرست مدل‌های {_label} دریافت نشد", $"{_label}'s model list couldn't be fetched"));
        var (pick, preferred) = ChooseModel(ids, _preferred);
        if (pick == null) throw new GeminiException(GeminiErrorKind.Unavailable, L.T($"{_label} مدلی برای ترجمه ندارد", $"{_label} has no model for translation"));
        Log.Info(preferred ? $"{_id}: using {pick}" : $"{_id}: none of the preferred models, using {pick}");
        return pick;
    }

    // speech, voice, safety-filter and embedding models share the list with the chat models
    private static readonly Regex NotChat = new(@"whisper|orpheus|tts|guard|embed|distil|audio", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The first preferred model the provider lists (no "thinking" variant), else its first chat model.</summary>
    internal static (string? Model, bool Preferred) ChooseModel(IReadOnlyList<string> ids, IReadOnlyList<string> preferred)
    {
        var chat = ids.Where(i => !NotChat.IsMatch(i)).ToList();
        foreach (var want in preferred)
            if (chat.FirstOrDefault(i => i.Contains(want, StringComparison.OrdinalIgnoreCase) && !i.Contains("thinking", StringComparison.OrdinalIgnoreCase)) is { } hit)
                return (hit, true);
        return (chat.FirstOrDefault(), false);
    }
}
