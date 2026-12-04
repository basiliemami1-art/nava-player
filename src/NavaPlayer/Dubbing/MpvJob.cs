using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using NavaPlayer.Services;
using static NavaPlayer.Interop.MpvNative;

namespace NavaPlayer.Dubbing;

/// <summary>One audio track of a file, as mpv lists it.</summary>
public sealed record MpvAudioTrack(long Id, string? Lang, string? Title, string? Codec, int Channels, bool Default);

/// <summary>
/// A short-lived, silent libmpv for work in the background: probing a file's tracks, decoding its
/// sound to a temporary WAV (ao=pcm, as fast as the CPU allows) or encoding it to a file (encoding
/// mode). Same network handling as the player (user agent, referer, proxy, reconnects).
/// </summary>
public sealed unsafe class MpvJob : IDisposable
{
    private IntPtr _h;
    private readonly Dictionary<string, string> _opts = new();

    public MpvJob(IReadOnlyDictionary<string, string>? headers = null)
    {
        Set("config", "no");
        Set("terminal", "no");
        Set("load-scripts", "no");
        Set("ytdl", "no");
        Set("input-default-bindings", "no");
        Set("sid", "no");
        Set("network-timeout", "30");
        Set("stream-lavf-o", "reconnect=1,reconnect_streamed=1,reconnect_on_network_error=1,reconnect_delay_max=20");
        string ua = Net.ChromeUserAgent;
        var fields = new List<string>();
        if (headers != null)
            foreach (var (k, v) in headers)
            {
                if (k.Equals("User-Agent", StringComparison.OrdinalIgnoreCase)) ua = v;
                else if (k.Equals("Referer", StringComparison.OrdinalIgnoreCase)) Set("referrer", v);
                else if (!v.Contains(',')) fields.Add(k + ": " + v);
            }
        Set("user-agent", ua);
        if (fields.Count > 0) Set("http-header-fields", string.Join(",", fields));
        if (Net.ProxyUrl is { } proxy && proxy.StartsWith("http", StringComparison.OrdinalIgnoreCase)) Set("http-proxy", proxy);
    }

    public MpvJob Set(string key, string value) { _opts[key] = value; return this; }

    public static string Num(double x) => x.ToString("0.######", CultureInfo.InvariantCulture);

    private void Opt(string k, string v)
    {
        var kp = AllocUtf8(k); var vp = AllocUtf8(v);
        try
        {
            if (mpv_set_option_string(_h, (byte*)kp, (byte*)vp) < 0) Log.Info($"mpvjob: option {k} refused");
        }
        finally { Marshal.FreeHGlobal(kp); Marshal.FreeHGlobal(vp); }
    }

    private string? Get(string name)
    {
        var np = AllocUtf8(name);
        try
        {
            var r = mpv_get_property_string(_h, (byte*)np);
            if (r == IntPtr.Zero) return null;
            try { return FromUtf8(r); } finally { mpv_free(r); }
        }
        finally { Marshal.FreeHGlobal(np); }
    }

    private void Command(params string[] parts)
    {
        var args = new IntPtr[parts.Length + 1];
        for (int i = 0; i < parts.Length; i++) args[i] = AllocUtf8(parts[i]);
        try { fixed (IntPtr* p = args) mpv_command(_h, p); }
        finally { foreach (var a in args) if (a != IntPtr.Zero) Marshal.FreeHGlobal(a); }
    }

    private bool Start()
    {
        _h = mpv_create();
        if (_h == IntPtr.Zero) return false;
        foreach (var (k, v) in _opts) Opt(k, v);
        int init = mpv_initialize(_h);
        if (init < 0) { Log.Info("mpvjob: mpv did not start: " + ErrorString(init)); return false; }
        var lvl = AllocUtf8("error");
        try { mpv_request_log_messages(_h, (byte*)lvl); } finally { Marshal.FreeHGlobal(lvl); }
        return true;
    }

    /// <summary>
    /// Plays <paramref name="source"/> to its end with the options set (an output file for encoding,
    /// ao=pcm for decoding). <paramref name="progress"/> gets the position and length now and then.
    /// Returns null when it went through, else the reason.
    /// </summary>
    public string? Run(string source, CancellationToken ct, Action<double, double>? progress = null, TimeSpan? limit = null)
    {
        Set("idle", "no");
        if (!Start()) return "mpv could not start";
        Command("loadfile", source);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        long nextReport = 0;
        string? lastError = null;
        bool started = false;
        while (true)
        {
            if (ct.IsCancellationRequested) return "cancelled";
            if (limit != null && sw.Elapsed > limit) return "took too long";
            var ev = mpv_wait_event(_h, 0.25);
            if (progress != null && sw.ElapsedMilliseconds >= nextReport)
            {
                nextReport = sw.ElapsedMilliseconds + 500;
                if (double.TryParse(Get("time-pos"), NumberStyles.Float, CultureInfo.InvariantCulture, out var pos))
                    progress(pos, double.TryParse(Get("duration"), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0);
            }
            switch (ev->EventId)
            {
                case EventId.StartFile: started = true; break;
                case EventId.LogMessage:
                    var lm = (EventLogMessage*)ev->Data;
                    lastError = (FromUtf8(lm->Text) ?? "").Trim();
                    break;
                case EventId.EndFile when started:
                    var ef = (EventEndFile*)ev->Data;
                    return ef->Reason == EndFileReason.Error ? ErrorString(ef->Error) + (lastError is { Length: > 0 } ? " (" + lastError + ")" : "") : null;
                case EventId.Shutdown: return "mpv stopped";
            }
        }
    }

    /// <summary>The audio tracks and length of a file or link (only its start is read).</summary>
    public (List<MpvAudioTrack> Tracks, double Duration)? Probe(string source, CancellationToken ct)
    {
        Set("idle", "yes").Set("vo", "null").Set("ao", "null").Set("vid", "no").Set("pause", "yes"); // paused: nothing is decoded, but a track has to be on (none at all ends the file)
        if (!Start()) return null;
        Command("loadfile", source);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!ct.IsCancellationRequested && sw.Elapsed < TimeSpan.FromSeconds(60))
        {
            var ev = mpv_wait_event(_h, 0.25);
            if (ev->EventId == EventId.EndFile)
            {
                Log.Info("mpvjob: probe could not open the file: " + ErrorString(((EventEndFile*)ev->Data)->Error));
                return null;
            }
            if (ev->EventId != EventId.FileLoaded) continue;
            var tracks = new List<MpvAudioTrack>();
            using var doc = JsonDocument.Parse(Get("track-list") ?? "[]");
            foreach (var t in doc.RootElement.EnumerateArray())
            {
                if (S(t, "type") != "audio") continue;
                tracks.Add(new MpvAudioTrack(t.GetProperty("id").GetInt64(), S(t, "lang"), S(t, "title"), S(t, "codec"),
                    t.TryGetProperty("demux-channel-count", out var cc) && cc.ValueKind == JsonValueKind.Number ? cc.GetInt32() : 2,
                    t.TryGetProperty("default", out var df) && df.ValueKind == JsonValueKind.True));
            }
            var dur = double.TryParse(Get("duration"), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0;
            return (tracks, dur);
        }
        return null;
    }

    /// <summary>Inspect consecutive decoded fields without changing the visible player's decoder.</summary>
    public string ProbeCadence(string source, double position, string? track, CancellationToken ct)
    {
        Set("vo", "null").Set("aid", "no").Set("hwdec", "no").Set("vd-lavc-threads", "1");
        Set("vf", "@idet:lavfi=[idet]").Set("deinterlace", "no").Set("video-sync", "audio");
        Set("start", Num(position)).Set("hr-seek-framedrop", "no").Set("keep-open", "always");
        if (long.TryParse(track, out long id) && id > 0) Set("vid", track!);
        if (ct.IsCancellationRequested || !Start()) return "unknown";
        Command("loadfile", source);
        (double Neither, double Top, double Bottom, double Interlaced, double Progressive)? baseline = null;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!ct.IsCancellationRequested && clock.Elapsed < TimeSpan.FromSeconds(5))
        {
            var ev = mpv_wait_event(_h, 0.10);
            if (ev->EventId is EventId.EndFile or EventId.Shutdown) break;
            if (!double.TryParse(Get("time-pos"), NumberStyles.Float, CultureInfo.InvariantCulture, out var time) ||
                time < position || Get("vf-metadata/idet") is not { } json || json.Length < 3) continue;
            using var doc = JsonDocument.Parse(json);
            double Count(string field) =>
                doc.RootElement.TryGetProperty("lavfi.idet." + field, out var v) &&
                double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : 0;
            var current = (Neither: Count("repeated.neither"), Top: Count("repeated.top"), Bottom: Count("repeated.bottom"),
                Interlaced: Count("multiple.tff") + Count("multiple.bff"), Progressive: Count("multiple.progressive"));
            // Seeking may decode partial GOPs. Only score the fields decoded after the requested position.
            baseline ??= current;
            var start = baseline.Value;
            double top = current.Top - start.Top, bottom = current.Bottom - start.Bottom;
            double fields = current.Neither - start.Neither + top + bottom;
            if (fields < 50) continue;
            double interlaced = current.Interlaced - start.Interlaced, progressive = current.Progressive - start.Progressive;
            if (interlaced + progressive < 30) continue;
            if (top >= fields * 0.07 && bottom >= fields * 0.07 &&
                (top + bottom) / fields is >= 0.2 and <= 0.6 && interlaced > progressive) return "telecine";
            if (top + bottom < fields * 0.1 && interlaced > 2 * progressive) return "interlaced";
            if (progressive > 2 * interlaced) return "progressive";
        }
        return "unknown";
    }

    private static string? S(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    public void Dispose()
    {
        if (_h != IntPtr.Zero) mpv_terminate_destroy(_h); // closes (and finishes) the output file
        _h = IntPtr.Zero;
    }
}
