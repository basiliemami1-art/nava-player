using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Threading;
using NavaPlayer.Services;
using static NavaPlayer.Interop.MpvNative;

namespace NavaPlayer.Playback;

/// <summary>A translated line to speak, on the subtitle clock. A draft may still be replaced by a better translation.</summary>
public readonly record struct DubLine(double Start, double End, string Text, bool Draft);

/// <summary>
/// "دوبلهٔ هوشمند": the Persian subtitle lines spoken by an online neural voice in time with the picture,
/// over the film's own sound, which is lowered while the voice speaks (like a documentary voice-over).
/// Lines are voiced up to <see cref="Ahead"/> seconds before they are due, each a little faster when it
/// has to fit its moment; the voice plays in a second, sound-only mpv that follows the player's output,
/// volume, speed and pause. Nothing is kept: each clip lives in memory and, while it plays, in a temp file.
/// </summary>
public sealed class AiDubber : IDisposable
{
    private const double Ahead = 40;        // voice lines this long before they are due
    private const double DraftAhead = 8;    // a draft translation waits this long for the better one
    private const double Preroll = 0.06;    // the sound output takes a moment to start
    private const double MaxLate = 1.4;     // a line that can't start by then is left out (sync matters more)
    private const double MaxFit = 1.3;      // the most a clip is sped up to fit its moment
    private const int MaxRate = 45;         // the most the voice itself is asked to hurry (%)

    private readonly Dispatcher _ui;
    private readonly MpvPlayer _main;
    private readonly Func<double, double, List<DubLine>> _lines;
    private readonly Dictionary<long, Entry> _entries = new();
    private readonly Dictionary<string, NeuralVoice.Clip> _recent = new();
    private readonly Queue<string> _recentOrder = new();
    private readonly Dictionary<string, double> _cps = new() { ["fa-IR-DilaraNeural"] = 13.0, ["fa-IR-FaridNeural"] = 12.5 };
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "NavaPlayer-dub");
    private MpvPlayer? _voice;
    private CancellationTokenSource _cts = new();
    private bool _enabled, _pumping, _mainPaused, _muted, _hurried, _duckWarned;
    private double _q = double.NaN, _mainSpeed = 1, _volume = 100, _fit = 1, _duckNow = 1;
    private int _pendingEnds, _fileNo, _errors;
    private long _lastRefresh, _retryAt;
    private Entry? _playing;
    private string? _playingFile, _device;
    private DispatcherTimer? _rampTimer, _unduckTimer;
    private double _rampTarget = 1;

    private sealed class Entry
    {
        public double Start, End, NextStart = double.NaN;
        public string Text = "";
        public bool Draft;
        public int Gen, Rate;
        public NeuralVoice.Clip? Clip;
        public bool Failed, Done;
    }

    public AiDubber(Dispatcher ui, MpvPlayer main, Func<double, double, List<DubLine>> lines)
    {
        _ui = ui;
        _main = main;
        _lines = lines;
    }

    /// <summary>Voice id (<see cref="NeuralVoice.Persian"/>).</summary>
    public string Voice { get; private set; } = NeuralVoice.Persian[0].Id;
    /// <summary>The film's own sound while the voice speaks (0…1).</summary>
    public double DuckLevel { get; set; } = 0.25;
    /// <summary>The voice's loudness next to the film (0…1.5).</summary>
    public double Gain { get; set; } = 1.0;
    public bool Enabled => _enabled;
    /// <summary>The level the duck filter should be built with (the af chain is rebuilt now and then).</summary>
    public double CurrentDuck => _enabled ? _duckNow : 1;

    /// <summary>A short state for the status line ("" while all is well), raised on the UI thread.</summary>
    public event Action<string>? StatusChanged;
    /// <summary>A line started speaking (for the on-screen "speaking" cue).</summary>
    public event Action<bool>? Speaking;

    public void Start(double volume, bool muted, double speed, bool paused)
    {
        _enabled = true;
        _volume = volume;
        _muted = muted;
        _mainSpeed = speed <= 0 ? 1 : speed;
        _mainPaused = paused;
        _errors = 0;
        _retryAt = 0;
        _cts = new CancellationTokenSource();
        try { Directory.CreateDirectory(_tempDir); foreach (var f in Directory.GetFiles(_tempDir, "*.mp3")) File.Delete(f); }
        catch { /* a file still open from a crash: left for next time */ }
        EnsureVoicePlayer();
    }

    public void Stop()
    {
        if (!_enabled) return;
        _enabled = false;
        _cts.Cancel();
        StopClip();
        _entries.Clear();
        _recent.Clear();
        _recentOrder.Clear();
        _rampTimer?.Stop();
        _unduckTimer?.Stop();
        _duckNow = _rampTarget = 1;
        var v = _voice;
        _voice = null;
        _pendingEnds = 0;
        v?.Dispose(); // the sound-only player goes with it: nothing stays in memory while dubbing is off
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true); } catch { /* in use: next start clears it */ }
    }

    public void SetVoice(string voice)
    {
        if (Voice == voice) return;
        Voice = voice;
        foreach (var e in _entries.Values) if (!e.Done) { e.Clip = null; e.Failed = false; e.Gen++; }
        Pump();
    }

    /// <summary>A new file or channel: everything voiced so far belongs to the old one.</summary>
    public void Reset()
    {
        if (!_enabled) return;
        _cts.Cancel();
        _cts = new CancellationTokenSource();
        StopClip();
        _entries.Clear();
        _q = double.NaN;
        Unduck(at: 0);
    }

    // ------------------------------------------------------------ the player's state

    public void OnPause(bool paused)
    {
        _mainPaused = paused;
        _voice?.SetFlag("pause", paused);
    }

    public void OnSpeed(double speed)
    {
        _mainSpeed = speed <= 0 ? 1 : speed;
        if (_playing != null) _voice?.SetDouble("speed", _mainSpeed * _fit * (_hurried ? 1.2 : 1));
    }

    public void OnVolume(double volume, bool muted)
    {
        _volume = volume;
        _muted = muted;
        ApplyVolume();
    }

    /// <summary>Every frame: <paramref name="q"/> is the time on the subtitle clock.</summary>
    public void OnTime(double q)
    {
        if (!_enabled) return;
        bool jumped = double.IsNaN(_q) || q < _q - 0.25 || q > _q + 0.9;
        _q = q;
        if (jumped) Jump(q);
        long now = Environment.TickCount64;
        if (jumped || now - _lastRefresh >= 250)
        {
            _lastRefresh = now;
            Refresh(q);
        }
        Schedule(q);
    }

    // ------------------------------------------------------------ lines and voicing

    private void Jump(double q)
    {
        StopClip();
        Unduck(at: 0);
        // what was before the new spot is not spoken late; a long line just begun still is
        foreach (var e in _entries.Values) if (e.Start < q - 0.4) e.Done = true;
    }

    private void Refresh(double q)
    {
        var lines = _lines(q - 2, q + Ahead);
        lines.Sort((a, b) => a.Start.CompareTo(b.Start));
        for (int i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            if (l.Draft && l.Start > q + DraftAhead) continue;
            var text = Speakable(l.Text);
            if (text == null) continue;
            long key = (long)Math.Round(l.Start * 100);
            if (!_entries.TryGetValue(key, out var e))
            {
                if (l.Start < q - 0.4) continue; // already past when first seen
                e = new Entry { Start = l.Start, Text = text };
                _entries[key] = e;
            }
            else if (e.Text != text && !e.Done)
            {
                e.Text = text; // a better translation came: voiced again
                e.Clip = null;
                e.Failed = false;
                e.Gen++;
            }
            e.End = Math.Max(l.End, l.Start + 0.6);
            e.Draft = l.Draft;
            e.NextStart = i + 1 < lines.Count ? lines[i + 1].Start : double.NaN;
        }
        // lines long gone are dropped (memory stays small however long the film)
        foreach (var k in _entries.Where(p => p.Value.End < q - 8 && p.Value != _playing).Select(p => p.Key).ToList()) _entries.Remove(k);
        Pump();
    }

    /// <summary>Voices the waiting lines one after another, the soonest first (on the UI thread; the network part is async).</summary>
    private async void Pump()
    {
        if (_pumping || !_enabled) return;
        if (Environment.TickCount64 < _retryAt) return;
        _pumping = true;
        try
        {
            while (_enabled)
            {
                double q = double.IsNaN(_q) ? 0 : _q;
                var e = _entries.Values.Where(x => x.Clip == null && !x.Failed && !x.Done && x.Start > q - 0.8)
                    .OrderBy(x => x.Start).FirstOrDefault();
                if (e == null) break;
                int gen = e.Gen, rate = RateFor(e);
                string text = e.Text, voice = Voice;
                string key = voice + "|" + rate.ToString(CultureInfo.InvariantCulture) + "|" + text;
                if (_recent.TryGetValue(key, out var kept))
                {
                    // heard a moment ago (a jump back): no need to ask again
                    e.Clip = kept;
                    e.Rate = rate;
                    continue;
                }
                var ct = _cts.Token;
                try
                {
                    var clip = await NeuralVoice.SynthesizeAsync(text, voice, rate, ct);
                    if (ct.IsCancellationRequested || !_enabled) break;
                    if (_errors > 0) { _errors = 0; StatusChanged?.Invoke(""); }
                    if (e.Gen != gen || voice != Voice) continue;
                    if (clip == null) { e.Failed = true; continue; }
                    e.Clip = clip;
                    e.Rate = rate;
                    Remember(key, clip);
                    Calibrate(voice, text, rate, clip.Seconds);
                    if (MainWindow.IsTestMode) Log.Info($"dub: voiced {e.Start:0.00} in {clip.Seconds:0.00}s (slot {Slot(e):0.00}, rate {rate}%) | {text}");
                }
                catch (OperationCanceledException) { if (!_enabled) break; }
                catch (NeuralVoiceException ex)
                {
                    if (!_enabled) break;
                    _errors++;
                    Log.Warn("dub: " + ex.Message);
                    StatusChanged?.Invoke(ex.Message);
                    if (_errors >= 2)
                    {
                        // the service is refusing or unreachable: wait a while instead of asking again and again
                        _retryAt = Environment.TickCount64 + Math.Min(60000, 10000 * _errors);
                        break;
                    }
                }
            }
        }
        finally { _pumping = false; }
    }

    /// <summary>The last clips stay in memory a while (≈ 20 KB each): a jump back replays them at once.</summary>
    private void Remember(string key, NeuralVoice.Clip clip)
    {
        if (!_recent.TryAdd(key, clip)) return;
        _recentOrder.Enqueue(key);
        while (_recentOrder.Count > 40) _recent.Remove(_recentOrder.Dequeue());
    }

    /// <summary>How much faster than normal the voice should speak so the line fits its moment.</summary>
    private int RateFor(Entry e)
    {
        double cps = _cps.TryGetValue(Voice, out var c) ? c : 13;
        double need = Letters(e.Text) / Slot(e);
        return Math.Clamp((int)Math.Round((need / cps - 1) * 100) + 8, 0, MaxRate);
    }

    /// <summary>The time the line may take: its own length plus a little, never into the next line.</summary>
    private static double Slot(Entry e)
    {
        double slot = Math.Max(e.End - e.Start, 0.6) + 0.35;
        if (!double.IsNaN(e.NextStart)) slot = Math.Min(slot, e.NextStart - e.Start - 0.12);
        return Math.Clamp(slot, 0.5, 30);
    }

    /// <summary>Learns how fast each voice really speaks (characters per second at normal rate).</summary>
    private void Calibrate(string voice, string text, int rate, double seconds)
    {
        int n = Letters(text);
        if (n < 10 || seconds < 0.5) return;
        double measured = n / seconds / (1 + rate / 100.0);
        _cps[voice] = _cps.TryGetValue(voice, out var c) ? c * 0.7 + measured * 0.3 : measured;
    }

    private static int Letters(string s) => Math.Max(1, s.Count(ch => char.IsLetterOrDigit(ch) || ch == ' '));

    private static readonly Regex Tags = new(@"<[^>]+>|\{[^}]*\}", RegexOptions.Compiled);
    private static readonly Regex Descriptions = new(@"\[[^\]]*\]|\([^)]*\)", RegexOptions.Compiled);
    /// <summary>A dialogue dash: at the start of a line, or after a sentence ("کی اونجاست؟ - منم").</summary>
    private static readonly Regex Dashes = new(@"(?:^|(?<=\n)|(?<=[.!?؟…»]))\s*[-–—]+\s+", RegexOptions.Compiled);
    private static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);

    /// <summary>What a voice should say of a subtitle line: no tags, sound descriptions or dialogue dashes; null for music or nothing.</summary>
    public static string? Speakable(string? fa)
    {
        if (string.IsNullOrWhiteSpace(fa) || fa.Contains('♪') || fa.Contains('♫')) return null;
        var t = Tags.Replace(fa, "");
        t = Descriptions.Replace(t, " ");
        t = Dashes.Replace(t, " ");
        t = Spaces.Replace(t.Replace('\n', ' '), " ").Trim();
        return t.Any(char.IsLetterOrDigit) ? t : null;
    }

    // ------------------------------------------------------------ playing

    private void Schedule(double q)
    {
        if (_mainPaused || _voice == null) return;
        if (_playing != null)
        {
            // the next line is due while this one still speaks: it hurries a little
            if (!_hurried && _entries.Values.Any(x => !x.Done && x != _playing && x.Start > _playing.Start && q >= x.Start - 0.05))
            {
                _hurried = true;
                _voice.SetDouble("speed", _mainSpeed * Math.Min(_fit * 1.2, 1.5));
            }
            return;
        }
        if (_pendingEnds > 0) return; // the clip just stopped is still closing
        Entry? e = null;
        foreach (var x in _entries.Values)
            if (!x.Done && x.Start <= q + Preroll && (e == null || x.Start < e.Start)) e = x;
        if (e == null) return;

        double late = Math.Max(0, q - e.Start);
        if (e.Clip == null)
        {
            if (late > MaxLate || q > e.End) Skip(e, e.Failed ? "nothing to say" : "not voiced in time");
            return;
        }
        double until = double.IsNaN(e.NextStart) ? e.End + 1.0 : e.NextStart;
        double room = until - Math.Max(q, e.Start) - 0.08;
        double fit = Math.Clamp(e.Clip.Seconds / Math.Max(room, 0.3), 1.0, MaxFit);
        if (late > MaxLate) { Skip(e, $"late {late:0.0}s"); return; }
        Play(e, fit, late);
    }

    private void Skip(Entry e, string why)
    {
        e.Done = true;
        if (MainWindow.IsTestMode) Log.Info($"dub: skipped {e.Start:0.00} ({why}) | {e.Text}");
    }

    private void Play(Entry e, double fit, double late)
    {
        var v = EnsureVoicePlayer();
        string file;
        try
        {
            Directory.CreateDirectory(_tempDir);
            file = Path.Combine(_tempDir, (++_fileNo).ToString(CultureInfo.InvariantCulture) + ".mp3");
            File.WriteAllBytes(file, e.Clip!.Mp3);
        }
        catch (Exception ex) { Log.Warn("dub: temp write failed: " + ex.Message); e.Done = true; return; }
        e.Done = true;
        _playing = e;
        _playingFile = file;
        _fit = fit;
        _hurried = false;
        var device = _main.GetString("audio-device");
        if (device != null && device != _device) { _device = device; v.SetString("audio-device", device); }
        v.SetDouble("speed", _mainSpeed * fit);
        v.SetFlag("pause", false);
        _pendingEnds++;
        v.Command("loadfile", file, "replace");
        Duck();
        Speaking?.Invoke(true);
        if (MainWindow.IsTestMode) Log.Info($"dub: play {e.Start:0.00} at {_q:0.00} late {late:0.00} len {e.Clip.Seconds:0.00}s fit {fit:0.00} rate {e.Rate}% | {e.Text}");
    }

    private void StopClip()
    {
        if (_playing == null) return;
        _playing = null;
        _voice?.Command("stop");
        Speaking?.Invoke(false);
    }

    private void OnVoiceEnded(EndFileReason reason, int error)
    {
        if (_pendingEnds > 0) _pendingEnds--;
        if (_playingFile != null && _pendingEnds == 0)
        {
            var f = _playingFile;
            _playingFile = null;
            try { File.Delete(f); } catch { /* still open a moment: the folder is cleared at stop */ }
        }
        if (_pendingEnds > 0) return;
        if (reason == EndFileReason.Error) Log.Warn("dub: clip failed to play: " + ErrorString(error));
        if (_playing != null)
        {
            _playing = null;
            Speaking?.Invoke(false);
        }
        Unduck(at: 350);
        if (!double.IsNaN(_q)) Schedule(_q); // a line waiting behind this one starts now, not at the next frame
    }

    private MpvPlayer EnsureVoicePlayer()
    {
        if (_voice != null) return _voice;
        var v = new MpvPlayer(_ui);
        void O(string k, string val) => v.SetOption(k, val);
        O("vid", "no");
        O("video", "no");
        O("audio-display", "no");
        O("force-window", "no");
        O("idle", "yes");
        O("keep-open", "no");
        O("osc", "no");
        O("load-scripts", "no");
        O("input-default-bindings", "no");
        O("input-builtin-bindings", "no");
        O("media-controls", "no");
        O("ytdl", "no");
        O("cache", "no");
        O("audio-client-name", "Nava Player");
        O("audio-pitch-correction", "yes"); // a hurried voice keeps its pitch
        O("volume-max", "150");
        if (MainWindow.IsTestMode) O("ao", "null");
        v.Initialize();
        v.EndFile += OnVoiceEnded;
        _voice = v;
        _device = null;
        ApplyVolume();
        return v;
    }

    private void ApplyVolume()
    {
        if (_voice == null) return;
        _voice.SetDouble("volume", Math.Clamp(_volume * Gain, 0, 150));
        _voice.SetFlag("mute", _muted);
    }

    // ------------------------------------------------------------ the film's own sound

    private void Duck()
    {
        _unduckTimer?.Stop();
        RampTo(DuckLevel);
    }

    private void Unduck(int at)
    {
        _unduckTimer?.Stop();
        if (at <= 0) { RampTo(1); return; }
        _unduckTimer ??= new DispatcherTimer(DispatcherPriority.Normal, _ui);
        _unduckTimer.Interval = TimeSpan.FromMilliseconds(at);
        _unduckTimer.Tick -= OnUnduckTick;
        _unduckTimer.Tick += OnUnduckTick;
        _unduckTimer.Start();
    }

    private void OnUnduckTick(object? sender, EventArgs e)
    {
        _unduckTimer!.Stop();
        if (_playing == null) RampTo(1);
    }

    /// <summary>The film's sound slides to the level in a few steps (a jump would click).</summary>
    private void RampTo(double target)
    {
        _rampTarget = target;
        if (Math.Abs(_duckNow - target) < 0.005) return;
        _rampTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(30), DispatcherPriority.Normal, (_, _) => RampStep(), _ui);
        _rampTimer.Start();
    }

    private void RampStep()
    {
        double step = _rampTarget < _duckNow ? 0.16 : 0.08; // down quickly, up gently
        _duckNow = Math.Abs(_rampTarget - _duckNow) <= step ? _rampTarget : _duckNow + Math.Sign(_rampTarget - _duckNow) * step;
        // the target names the filter: sent to "all", the graph's last filter (which has no commands) decides the result
        int r = _main.Command("af-command", "navaduck", "volume", _duckNow.ToString("0.###", CultureInfo.InvariantCulture), "volume");
        if (r < 0 && !_duckWarned) { _duckWarned = true; Log.Warn("dub: the duck filter did not take the command: " + ErrorString(r)); }
        if (Math.Abs(_duckNow - _rampTarget) < 0.005) _rampTimer!.Stop();
    }

    public void Dispose() => Stop();
}
