using System.Globalization;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using NavaPlayer.Services;

namespace NavaPlayer.Translation;

/// <summary>
/// The models Google's API offers to the viewer's key, asked from Google itself (one small request a
/// day): the newest stable Gemini Flash takes over from the built-in one when Google brings one out,
/// and Gemma's candidates come from the same list. The answer is kept in the settings, so nothing
/// waits for it at the start; a model Google then refuses is dropped for the built-in one.
/// </summary>
public static class ModelCatalog
{
    /// <summary>The model this version of Nava was written and tested with.</summary>
    public const string BuiltInGemini = "gemini-3.8-flash";
    private const string BuiltInGemma = "gemma-4-31b-it";
    /// <summary>Gemini Helium (December 2026): Google's newest model with a free tier.</summary>
    public const string BuiltInHelium = "gemini-helium";
    /// <summary>Gemini Hydrogen, which Helium succeeds: for a key or region that is not offered Helium.</summary>
    private const string BuiltInHydrogen = "gemini-4-hydrogen";

    // automated test runs (NAVA_TEST=1) may point at a local stand-in
    private static readonly string ListUrl =
        (TextEngine.TestBase("NAVA_GEMINI_BASE") is { } test ? test.TrimEnd('/') : "https://generativelanguage.googleapis.com/v1beta/models") + "?pageSize=1000";

    private static readonly Regex Flash = new(@"^gemini-(\d+)(?:\.(\d+))?-flash$", RegexOptions.CultureInvariant);
    // Google names these without a fixed place for the number ("gemini-4-hydrogen", "gemini-helium", "gemini-live-1")
    private static readonly Regex HeliumName = new(@"^gemini-(?:(\d+)(?:\.(\d+))?-)?(helium|hydrogen)(?:-([1-9]\d?)(?:\.(\d+))?)?$", RegexOptions.CultureInvariant);
    private static readonly Regex GemmaName = new(@"^gemma-(\d+)(n?)-.*?(\d+)b(?:-[a-z0-9]+)*-it$", RegexOptions.CultureInvariant);
    private static readonly object Gate = new();
    private static Task? _refresh;
    private static string? _refused, _heliumRefused;
    private static List<string>? _gemma;

    /// <summary>The Gemini model in use: the newest stable Flash Google lists, or the built-in one.</summary>
    public static string Gemini
    {
        get
        {
            var s = SettingsService.Current;
            var found = s.GeminiModelFound;
            return found is { Length: > 0 } && found != _refused && Newer(found, BuiltInGemini) ? found : BuiltInGemini;
        }
    }

    /// <summary>"Gemini 3.8", for the status line and the menus.</summary>
    public static string GeminiLabel =>
        Flash.Match(Gemini) is { Success: true } m ? "Gemini " + m.Groups[1].Value + (m.Groups[2].Success ? "." + m.Groups[2].Value : "") : "Gemini";

    /// <summary>The Helium model in use: what Google's list offers this key (Hydrogen where Helium is missing), or the built-in one.</summary>
    public static string Helium
    {
        get
        {
            var found = SettingsService.Current.HeliumModelFound;
            var first = HeliumRank(found) > 0 ? found : BuiltInHelium;
            return first != _heliumRefused ? first : first == BuiltInHydrogen ? BuiltInHelium : BuiltInHydrogen;
        }
    }

    /// <summary>"Gemini Helium" or "Gemini 4 Hydrogen", for the status line.</summary>
    public static string HeliumLabel
    {
        get
        {
            var m = HeliumName.Match(Helium);
            static string Number(Group whole, Group part) => whole.Success ? " " + whole.Value + (part.Success ? "." + part.Value : "") : "";
            return "Gemini" + Number(m.Groups[1], m.Groups[2]) + (m.Groups[3].Value == "hydrogen" ? " Hydrogen" : " Helium") + Number(m.Groups[4], m.Groups[5]);
        }
    }

    /// <summary>Google does not offer this key the Helium asked for. True: another one is worth asking (Hydrogen).</summary>
    public static bool RefuseHelium(string model)
    {
        if (_heliumRefused != null) return false;
        _heliumRefused = model;
        Log.Info($"models: {model} is not offered; {Helium} instead");
        return true;
    }

    /// <summary>Another key may be offered other models: ask again, and try Helium again.</summary>
    public static void KeyChanged()
    {
        _refused = _heliumRefused = null;
        SettingsService.Current.GeminiModelsChecked = default;
        SettingsService.Current.HeliumModelFound = "";
    }

    /// <summary>Gemma's models, best first (what the list offered last; the built-in name before any list).</summary>
    public static IReadOnlyList<string> Gemma
    {
        get
        {
            lock (Gate)
            {
                if (_gemma != null) return _gemma;
                var saved = (SettingsService.Current.GemmaModelsFound ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                return saved.Length > 0 ? saved : new[] { BuiltInGemma, "gemma-4-26b-a4b-it" };
            }
        }
    }

    /// <summary>Asks Google for its list when the last answer is older than a day (in the background; nothing waits).</summary>
    public static void RefreshSoon()
    {
        var s = SettingsService.Current;
        var key = s.GeminiApiKey.Trim();
        if (key.Length == 0 || DateTime.UtcNow - s.GeminiModelsChecked < TimeSpan.FromHours(24)) return;
        lock (Gate)
        {
            if (_refresh is { IsCompleted: false }) return;
            _refresh = Task.Run(() => RefreshAsync(key, CancellationToken.None));
        }
    }

    /// <summary>Google refused the model the list named (not for this key, a changed interface): the built-in one from now on.</summary>
    public static bool Refuse(string model)
    {
        if (model == BuiltInGemini || _refused == model) return false;
        _refused = model;
        Log.Info($"models: {model} was refused; back to {BuiltInGemini}");
        return true;
    }

    internal static async Task RefreshAsync(string key, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, ListUrl);
            req.Headers.Add("x-goog-api-key", key);
            var (status, text, _) = await TextEngine.SendAsync(req, "Google", ct, TimeSpan.FromSeconds(30));
            if (status != 200 || JsonNode.Parse(text)?["models"] is not JsonArray models)
            {
                Log.Info($"models: the list was not given (HTTP {status})");
                return;
            }
            var names = models.OfType<JsonObject>()
                .Where(m => (m["supportedGenerationMethods"]?.ToJsonString() ?? "").Contains("generateContent", StringComparison.Ordinal))
                .Select(m => (m["name"]?.ToString() ?? "").Replace("models/", ""))
                .Where(n => n.Length > 0).ToList();
            var (flash, gemma) = Pick(names);
            var helium = PickHelium(names) ?? "";
            var s = SettingsService.Current;
            lock (Gate) _gemma = gemma.Count > 0 ? gemma : null;
            bool changed = s.GeminiModelFound != (flash ?? "") || s.GemmaModelsFound != string.Join(",", gemma) || s.HeliumModelFound != helium;
            s.GeminiModelFound = flash ?? "";
            s.GemmaModelsFound = string.Join(",", gemma);
            s.HeliumModelFound = helium;
            s.GeminiModelsChecked = DateTime.UtcNow;
            SettingsService.Save(notify: false);
            if (changed) Log.Info($"models: Gemini → {Gemini}{(flash != null && flash != Gemini ? " (listed: " + flash + ")" : "")}; Gemma → {(gemma.Count > 0 ? string.Join(", ", gemma) : "-")}; Helium → {(helium.Length > 0 ? helium : "not listed")}");
        }
        catch (Exception ex) when (ex is GeminiException or System.Text.Json.JsonException or HttpRequestException)
        {
            Log.Info("models: the list was not read: " + ex.Message);
        }
    }

    /// <summary>
    /// From the names Google lists: the newest stable Flash (a plain "gemini-N.M-flash": no lite, preview,
    /// live, image or speech variant), and Gemma's instruction models, newest and largest first (the
    /// ones made for phones last).
    /// </summary>
    internal static (string? Flash, List<string> Gemma) Pick(IEnumerable<string> names)
    {
        var all = names.ToList();
        var flash = all.Where(n => Flash.IsMatch(n)).OrderByDescending(Version).FirstOrDefault();
        var gemma = all.Select(n => (Name: n, M: GemmaName.Match(n))).Where(x => x.M.Success)
            .Select(x => (x.Name, Score: (x.M.Groups[2].Value == "n" ? 0 : 1000)
                + double.Parse(x.M.Groups[1].Value, CultureInfo.InvariantCulture) * 100
                + Math.Min(double.Parse(x.M.Groups[3].Value, CultureInfo.InvariantCulture), 99)))
            .OrderByDescending(x => x.Score).Select(x => x.Name).Take(3).ToList();
        return (flash, gemma);
    }

    /// <summary>The newest stable Helium in Google's list (no preview or dated variant), else the newest Hydrogen, or null.</summary>
    internal static string? PickHelium(IEnumerable<string> names) =>
        names.Where(n => HeliumRank(n) > 0).OrderByDescending(HeliumRank).FirstOrDefault();

    private static double HeliumRank(string? name)
    {
        var m = HeliumName.Match(name ?? "");
        if (!m.Success) return 0;
        static int N(Group g) => g.Success ? int.Parse(g.Value, CultureInfo.InvariantCulture) : 0;
        return (m.Groups[3].Value == "helium" ? 1e9 : 1) + N(m.Groups[1]) * 1e6 + N(m.Groups[2]) * 1e4 + N(m.Groups[4]) * 1e2 + N(m.Groups[5]);
    }

    private static double Version(string name)
    {
        var m = Flash.Match(name);
        if (!m.Success) return 0;
        return int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * 1000
            + (m.Groups[2].Success ? int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) : 0);
    }

    private static bool Newer(string name, string than) => Version(name) > Version(than);
}
