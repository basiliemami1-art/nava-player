using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NavaPlayer.Services;

namespace NavaPlayer.Translation;

/// <summary>
/// What translation learned about one film or series, kept across episodes: the glossary (names, terms),
/// who says تو and who says شما to whom, and the lines the viewer corrected. A new episode starts from it,
/// so names and forms of address stay the same through the whole series.
/// </summary>
public sealed class SeriesMemory
{
    private const int MaxGlossary = 60;
    private const int MaxCorrections = 300;

    public string Key { get; set; } = "";
    public string? Title { get; set; }
    public string? Topic { get; set; }
    public string? Register { get; set; }
    public string? Address { get; set; }
    public List<MemoryTerm> Glossary { get; set; } = new();
    public List<MemoryCorrection> Corrections { get; set; } = new();
    public DateTime Updated { get; set; }

    public sealed class MemoryTerm
    {
        public string Term { get; set; } = "";
        public string Fa { get; set; } = "";
    }

    public sealed class MemoryCorrection
    {
        public string Source { get; set; } = "";
        public string Fa { get; set; } = "";
    }

    private static readonly object FileGate = new();

    public static string Dir => AppPaths.Ensure(Path.Combine(AppPaths.DataDir, "translation-memory"));

    private static string FileFor(string key) =>
        Path.Combine(Dir, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..20].ToLowerInvariant() + ".json");

    // Pre-migration files have no language metadata and may contain mixed corrections.
    // Leave them untouched. They cannot safely be assigned to a guessed language.
    internal static SeriesMemory ForTarget(string key, string? title, TargetLang target) =>
        Load($"v2|{target.Code}|{key}", title);

    public static SeriesMemory Load(string key, string? title)
    {
        try
        {
            lock (FileGate)
            {
                var file = FileFor(key);
                if (File.Exists(file) && JsonSerializer.Deserialize<SeriesMemory>(PrivateStore.Read(file)) is { } m && m.Key == key)
                    return m;
            }
        }
        catch (Exception ex) { Log.Warn("translation memory load failed: " + ex.Message); }
        return new SeriesMemory { Key = key, Title = title };
    }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsEmpty => Glossary.Count == 0 && Corrections.Count == 0 && string.IsNullOrWhiteSpace(Address);

    public void Save()
    {
        try
        {
            Updated = DateTime.UtcNow;
            lock (FileGate) PrivateStore.Write(FileFor(Key), JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) { Log.Warn("translation memory save failed: " + ex.Message); }
    }

    /// <summary>The episode's glossary run found these: new terms join, known ones keep their first rendering.</summary>
    public void Learn(TranslationContext ctx, ISet<string> skipTerms)
    {
        lock (this)
        {
            if (!string.IsNullOrWhiteSpace(ctx.Topic)) Topic = ctx.Topic;
            if (!string.IsNullOrWhiteSpace(ctx.Register)) Register = ctx.Register;
            if (!string.IsNullOrWhiteSpace(ctx.Address)) Address = ctx.Address;
            foreach (var g in ctx.Glossary)
            {
                if (skipTerms.Contains(g.Term)) continue;
                if (Glossary.Any(x => string.Equals(x.Term, g.Term, StringComparison.OrdinalIgnoreCase))) continue;
                Glossary.Add(new MemoryTerm { Term = g.Term, Fa = g.Fa });
            }
            if (Glossary.Count > MaxGlossary) Glossary.RemoveRange(0, Glossary.Count - MaxGlossary);
        }
    }

    public void AddCorrection(string source, string fa)
    {
        lock (this)
        {
            var norm = Normalize(source);
            Corrections.RemoveAll(c => Normalize(c.Source) == norm);
            Corrections.Add(new MemoryCorrection { Source = source, Fa = fa });
            if (Corrections.Count > MaxCorrections) Corrections.RemoveRange(0, Corrections.Count - MaxCorrections);
        }
    }

    /// <summary>The viewer's own Persian for exactly this line, if they corrected it before.</summary>
    public string? CorrectionFor(string source)
    {
        var norm = Normalize(source);
        lock (this) return Corrections.LastOrDefault(c => Normalize(c.Source) == norm)?.Fa;
    }

    /// <summary>Lines compare without case, punctuation at the ends and line breaks.</summary>
    public static string Normalize(string s) =>
        string.Join(' ', s.Replace('\n', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries)).Trim(' ', '.', '!', '?', ',', '-', '"', '\'').ToLowerInvariant();
}
