using System.Buffers;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using NavaPlayer.Services;

namespace NavaPlayer.Speech;

/// <summary>A word as it was said (times in seconds from the start of the sound that was given).</summary>
public readonly record struct SpokenWord(double Start, double End, string Text);

/// <summary>
/// TinyASR on this computer: which language is spoken, and the words with their times. Nothing leaves the PC, no key
/// or quota is involved, and an ordinary processor does it 50 to 100 times faster than the sound plays. A model stays
/// loaded while it is in use (about 40 MB) and is let go a minute later.
/// </summary>
public static unsafe class SpeechEngine
{
    private const string Lib = "tinyasr_native.dll";
    public const int Rate = 16000;

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern uint tinyasr_version();
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr tinyasr_load_file([MarshalAs(UnmanagedType.LPUTF8Str)] string asr, [MarshalAs(UnmanagedType.LPUTF8Str)] string vad, byte* err, nuint errLength);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void tinyasr_free(IntPtr models);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void tinyasr_set_threads(IntPtr models, uint threads);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern uint tinyasr_lang_count(IntPtr models);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr tinyasr_lang(IntPtr models, uint i);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr tinyasr_file_new(IntPtr models, [MarshalAs(UnmanagedType.LPUTF8Str)] string lang, uint beam, byte* err, nuint errLength);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void tinyasr_file_push(IntPtr file, float* pcm, nuint n);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void tinyasr_file_finish(IntPtr file);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr tinyasr_file_next(IntPtr file);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void tinyasr_file_free(IntPtr file);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr tinylid_load(byte* data, nuint n);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void tinylid_free(IntPtr model);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern int tinylid_detect(IntPtr model, float* pcm, nuint n, [MarshalAs(UnmanagedType.LPUTF8Str)] string? among, byte* lang, nuint langLength, float* p);

    private static readonly object Gate = new();
    private static IntPtr _asr, _lid;
    private static string _pack = "";
    private static long _used;
    private static Timer? _idle;

    private static bool? _available;
    /// <summary>The recognizer came with this copy of Nava and runs on this processor.</summary>
    public static bool Available
    {
        get
        {
            if (_available is { } known) return known;
            try { _available = tinyasr_version() >= 10; }
            catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
            {
                Log.Info("speech on this computer is not available: " + ex.GetType().Name);
                _available = false;
            }
            return _available.Value;
        }
    }

    /// <summary>At least one language can be heard right now.</summary>
    public static bool Ready => Available && SpeechPacks.Installed.Count > 0;

    // half of the real cores at most: the film keeps the others
    private static uint Threads => (uint)Math.Clamp(Environment.ProcessorCount / 4, 1, 4);

    /// <summary>
    /// The language spoken in a stretch of sound (30 seconds are plenty) and how sure that is; null when nobody speaks.
    /// With <paramref name="among"/>, the likeliest of those.
    /// </summary>
    public static (string Language, double Sure)? Language(ReadOnlySpan<float> pcm, IEnumerable<string>? among = null)
    {
        if (pcm.Length < Rate / 2) return null;
        if (pcm.Length > 30 * Rate) pcm = pcm[..(30 * Rate)];
        lock (Gate)
        {
            if (_lid == IntPtr.Zero)
            {
                var file = File.ReadAllBytes(SpeechPacks.LanguageFinderFile);
                fixed (byte* p = file) _lid = tinylid_load(p, (nuint)file.Length);
                if (_lid == IntPtr.Zero) throw new InvalidDataException("tinylid: the model could not be read");
            }
            Used();
            byte* lang = stackalloc byte[32];
            float sure = 0;
            int found;
            fixed (float* p = pcm) found = tinylid_detect(_lid, p, (nuint)pcm.Length, among == null ? null : string.Join(",", among), lang, 32, &sure);
            return found == 1 && Marshal.PtrToStringUTF8((IntPtr)lang) is { Length: > 0 } code ? (code, sure) : null;
        }
    }

    /// <summary>The words said in a stretch of sound. Takes a moment: call it away from the interface.</summary>
    public static List<SpokenWord> Hear(ReadOnlySpan<float> pcm, string language, CancellationToken ct = default)
    {
        var words = new List<SpokenWord>();
        if (pcm.Length < Rate / 5) return words;
        lock (Gate)
        {
            var models = Load(language, out string code);
            byte* err = stackalloc byte[256];
            var file = tinyasr_file_new(models, code, 0, err, 256);
            if (file == IntPtr.Zero) throw new InvalidDataException("tinyasr: " + Marshal.PtrToStringUTF8((IntPtr)err));
            try
            {
                fixed (float* p = pcm)
                    for (int i = 0; i < pcm.Length; i += Rate)
                    {
                        ct.ThrowIfCancellationRequested();
                        tinyasr_file_push(file, p + i, (nuint)Math.Min(Rate, pcm.Length - i));
                        Take(file, words);
                    }
                tinyasr_file_finish(file);
                Take(file, words);
            }
            finally { tinyasr_file_free(file); Used(); }
        }
        if (SpeechPacks.Plain(language) == "en")
            for (int i = 0; i < words.Count; i++) words[i] = words[i] with { Text = Thousands(words[i].Text) };
        return words;
    }

    /// <summary>"ten thousand" now and then comes out as "10,00", which no English number looks like: a zero is missing.</summary>
    internal static string Thousands(string word) => System.Text.RegularExpressions.Regex.Replace(word, @"^(\D*\d{1,3}(?:,\d{3})*,00)(?!\d)", "${1}0");

    private static void Take(IntPtr file, List<SpokenWord> words)
    {
        while (tinyasr_file_next(file) is var json && json != IntPtr.Zero)
        {
            using var doc = JsonDocument.Parse(Marshal.PtrToStringUTF8(json)!);
            foreach (var w in doc.RootElement.EnumerateArray())
            {
                var text = w.GetProperty("text").GetString() ?? "";
                double start = w.GetProperty("start").GetDouble(), end = w.GetProperty("end").GetDouble();
                // "join": belongs to the word before without a space (Chinese characters, a trailing sign)
                if (w.TryGetProperty("join", out var join) && join.ValueKind == JsonValueKind.True && words.Count > 0)
                    words[^1] = new(words[^1].Start, Math.Max(words[^1].End, end), words[^1].Text + text);
                else if (!string.IsNullOrWhiteSpace(text)) words.Add(new(start, Math.Max(start, end), text.Trim()));
            }
        }
    }

    private static IntPtr Load(string language, out string code)
    {
        var pack = SpeechPacks.InstalledFor(language) ?? throw new InvalidOperationException("no speech pack for " + language);
        if (_asr == IntPtr.Zero || _pack != pack.Id)
        {
            if (_asr != IntPtr.Zero) { tinyasr_free(_asr); _asr = IntPtr.Zero; }
            byte* err = stackalloc byte[512];
            _asr = tinyasr_load_file(SpeechPacks.FileOf(pack), SpeechPacks.SpeechFinderFile, err, 512);
            if (_asr == IntPtr.Zero) throw new InvalidDataException("tinyasr: " + Marshal.PtrToStringUTF8((IntPtr)err));
            _pack = pack.Id;
            tinyasr_set_threads(_asr, Threads);
            Log.Info($"speech: {pack.Id} loaded, {Threads} thread(s)");
        }
        // the model's own name for the language ("uz-Latn")
        code = language;
        for (uint i = 0; i < tinyasr_lang_count(_asr); i++)
            if (Marshal.PtrToStringUTF8(tinyasr_lang(_asr, i)) is { } own && SpeechPacks.Plain(own) == SpeechPacks.Plain(language))
            {
                if (own.Equals(language, StringComparison.OrdinalIgnoreCase) || code == language) code = own;
                if (own.Equals(language, StringComparison.OrdinalIgnoreCase)) break;
            }
        return _asr;
    }

    private static void Used()
    {
        _used = Environment.TickCount64;
        _idle ??= new Timer(_ =>
        {
            if (!Monitor.TryEnter(Gate)) return;
            try { if (Environment.TickCount64 - _used > 60_000) Free(); }
            finally { Monitor.Exit(Gate); }
        }, null, 30_000, 30_000);
    }

    /// <summary>Lets the models go (a pack is about to be removed).</summary>
    public static void Release() { lock (Gate) Free(); }

    private static void Free()
    {
        if (_asr != IntPtr.Zero) tinyasr_free(_asr);
        if (_lid != IntPtr.Zero) tinylid_free(_lid);
        _asr = _lid = IntPtr.Zero;
        _pack = "";
        _idle?.Dispose();
        _idle = null;
    }
}
