using System.IO;
using System.Net;
using System.Net.WebSockets;
using System.Security;
using System.Security.Cryptography;
using System.Text;

namespace NavaPlayer.Services;

/// <summary>
/// Natural speech from Microsoft Edge's online "read aloud" neural voices — the service
/// Edge itself reads pages aloud with: no key, no account, nothing installed or kept on the PC.
/// One connection carries one line after another (≈ 0.5 s each) and is closed after a minute
/// without use. The service is unofficial: a refusal is reported, never retried in a loop.
/// </summary>
public static class NeuralVoice
{
    public sealed record VoiceInfo(string Id, string Name, string Gender);

    private static readonly VoiceInfo[] FaVoices =
    {
        new("fa-IR-DilaraNeural", L.T("دلارا", "Dilara"), L.T("زن", "female")),
        new("fa-IR-FaridNeural", L.T("فرید", "Farid"), L.T("مرد", "male")),
    };

    /// <summary>The voices (female, then male) of the language subtitles are translated into.</summary>
    public static VoiceInfo[] Persian => Voices(TargetLanguage.Current);

    public static VoiceInfo[] Voices(TargetLang lang) => lang.Code == "fa" ? FaVoices :
        lang.Voices.Select((id, i) => new VoiceInfo(id, NameOf(id), i == 0 ? L.T("زن", "female") : L.T("مرد", "male"))).ToArray();

    /// <summary>"en-US-JennyNeural" → "Jenny".</summary>
    private static string NameOf(string id)
    {
        var n = id.Split('-')[^1];
        return n.EndsWith("Neural", StringComparison.Ordinal) ? n[..^6] : n;
    }

    public static VoiceInfo Find(string? id) => Persian.FirstOrDefault(v => v.Id == id) ?? Persian[0];

    /// <summary>Speech as MP3 (24 kHz mono, the silence at both ends cut off) and how long it plays.</summary>
    public sealed record Clip(byte[] Mp3, double Seconds);

    private const string Token = "6A5AA1D4EAFF4E9FB37E23D68491D6F4";
    private const string EdgeVersion = "143.0.3650.75";
    private const string Endpoint = "wss://speech.platform.bing.com/consumer/speech/synthesize/readaloud/edge/v1";
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static ClientWebSocket? _ws;
    private static long _lastUse;
    /// <summary>The server's clock minus ours: every connection is signed with the current time.</summary>
    private static double _clockSkew;
    private static Timer? _idleTimer;

    /// <summary>
    /// Speaks <paramref name="text"/> with <paramref name="voice"/>, <paramref name="ratePercent"/> faster
    /// (or slower) than normal. Null when the line holds nothing to say. Throws <see cref="NeuralVoiceException"/>.
    /// </summary>
    public static async Task<Clip?> SynthesizeAsync(string text, string voice, int ratePercent, CancellationToken ct)
    {
        await Gate.WaitAsync(ct);
        try
        {
            for (int attempt = 0; ; attempt++)
            {
                ct.ThrowIfCancellationRequested();
                bool fresh = _ws is not { State: WebSocketState.Open };
                try
                {
                    var ws = fresh ? await ConnectAsync(ct) : _ws!;
                    var mp3 = await RequestAsync(ws, text, voice, ratePercent);
                    _lastUse = Environment.TickCount64;
                    var t = Mp3Frames.Trim(mp3);
                    return t == null ? null : new Clip(t.Value.Data, t.Value.Seconds);
                }
                catch (Exception ex) when (ex is WebSocketException or IOException or OperationCanceledException or InvalidDataException && !ct.IsCancellationRequested)
                {
                    Drop();
                    // a kept connection the server closed meanwhile: once more on a new one
                    if (fresh || attempt > 0) throw new NeuralVoiceException(L.T("پاسخ سرویس صدا قطع شد — ", "The voice service's reply was cut off — ") + ex.Message);
                }
            }
        }
        finally { Gate.Release(); }
    }

    private static async Task<ClientWebSocket> ConnectAsync(CancellationToken ct)
    {
        for (int attempt = 0; ; attempt++)
        {
            var ws = new ClientWebSocket();
            var o = ws.Options;
            o.SetRequestHeader("Origin", "chrome-extension://jdiccldimpdaibmpdkjnbmckianbfold");
            var major = EdgeVersion.Split('.')[0];
            o.SetRequestHeader("User-Agent", $"Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/{major}.0.0.0 Safari/537.36 Edg/{major}.0.0.0");
            o.SetRequestHeader("Pragma", "no-cache");
            o.SetRequestHeader("Cache-Control", "no-cache");
            o.SetRequestHeader("Accept-Language", "en-US,en;q=0.9");
            o.SetRequestHeader("Cookie", "muid=" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16)) + ";");
            o.CollectHttpResponseDetails = true;
            o.KeepAliveInterval = TimeSpan.FromSeconds(20);
            var s = SettingsService.Current;
            if (s.ProxyMode == "none") o.Proxy = null;
            else if (s.ProxyMode == "custom" && Net.ProxyUrl is { } url) o.Proxy = new WebProxy(url);

            var url2 = $"{Endpoint}?TrustedClientToken={Token}&ConnectionId={Guid.NewGuid():N}&Sec-MS-GEC={Signature()}&Sec-MS-GEC-Version=1-{EdgeVersion}";
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(12));
            try
            {
                await ws.ConnectAsync(new Uri(url2), timeout.Token);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                int status = (int)ws.HttpStatusCode;
                bool skewFixed = false;
                // a wrong PC clock spoils the signature: the server's own time (its Date header) fixes it
                if (status == 403 && ws.HttpResponseHeaders is { } hdr && hdr.TryGetValue("Date", out var dates)
                    && DateTimeOffset.TryParse(dates.FirstOrDefault(), out var server))
                {
                    var skew = (server - DateTimeOffset.UtcNow).TotalSeconds;
                    skewFixed = Math.Abs(skew - _clockSkew) > 60;
                    _clockSkew = skew;
                }
                ws.Dispose();
                if (attempt == 0 && skewFixed) continue;
                Log.Warn($"voice: connect failed ({status}): {ex.GetBaseException().Message}");
                throw new NeuralVoiceException(status switch
                {
                    403 => L.T("سرویس صدای Microsoft درخواست را نپذیرفت (۴۰۳)", "Microsoft's voice service refused the request (403)"),
                    429 => L.T("سرویس صدای Microsoft موقتاً درخواست نمی‌پذیرد (۴۲۹)", "Microsoft's voice service isn't accepting requests right now (429)"),
                    0 => L.T("اتصال به سرویس صدای Microsoft برقرار نشد (شبکه یا فیلترشکن)", "Couldn't connect to Microsoft's voice service (network or VPN)"),
                    _ => L.T($"سرویس صدای Microsoft در دسترس نیست ({Fa.Digits(status.ToString())})", $"Microsoft's voice service isn't available ({Fa.Digits(status.ToString())})"),
                });
            }
            await SendText(ws, $"X-Timestamp:{Timestamp()}\r\nContent-Type:application/json; charset=utf-8\r\nPath:speech.config\r\n\r\n" +
                "{\"context\":{\"synthesis\":{\"audio\":{\"metadataoptions\":{\"sentenceBoundaryEnabled\":\"false\",\"wordBoundaryEnabled\":\"false\"},\"outputFormat\":\"audio-24khz-48kbitrate-mono-mp3\"}}}}");
            _ws = ws;
            _idleTimer ??= new Timer(_ => CloseIfIdle(), null, 15000, 15000);
            return ws;
        }
    }

    /// <summary>One line on an open connection: the MP3 of the whole turn.</summary>
    private static async Task<byte[]> RequestAsync(ClientWebSocket ws, string text, string voice, int ratePercent)
    {
        var rate = (ratePercent >= 0 ? "+" : "") + ratePercent + "%";
        var ssml = "<speak version='1.0' xmlns='http://www.w3.org/2001/10/synthesis' xml:lang='en-US'>" +
                   $"<voice name='{voice}'><prosody pitch='+0Hz' rate='{rate}' volume='+0%'>{SecurityElement.Escape(text)}</prosody></voice></speak>";
        await SendText(ws, $"X-RequestId:{Guid.NewGuid():N}\r\nContent-Type:application/ssml+xml\r\nX-Timestamp:{Timestamp()}Z\r\nPath:ssml\r\n\r\n{ssml}");

        // a turn is not cancelled half way (the connection would be left mid-answer): it is short, and times out
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var audio = new MemoryStream();
        var msg = new MemoryStream();
        var buf = new byte[16384];
        while (true)
        {
            var r = await ws.ReceiveAsync(buf, timeout.Token);
            if (r.MessageType == WebSocketMessageType.Close)
                throw new WebSocketException("closed by the server: " + ws.CloseStatusDescription);
            msg.Write(buf, 0, r.Count);
            if (!r.EndOfMessage) continue;
            var data = msg.GetBuffer();
            int len = (int)msg.Length;
            msg.SetLength(0);
            if (r.MessageType == WebSocketMessageType.Text)
            {
                if (Encoding.UTF8.GetString(data, 0, len).Contains("Path:turn.end", StringComparison.Ordinal)) break;
            }
            else if (len >= 2)
            {
                // binary: a 2-byte header length, the header ("Path:audio"), then MP3 data
                int hl = data[0] << 8 | data[1];
                if (2 + hl > len) throw new InvalidDataException("bad audio frame");
                audio.Write(data, 2 + hl, len - 2 - hl);
            }
        }
        return audio.ToArray();
    }

    private static Task SendText(ClientWebSocket ws, string s) =>
        ws.SendAsync(Encoding.UTF8.GetBytes(s), WebSocketMessageType.Text, true, CancellationToken.None);

    /// <summary>Sec-MS-GEC: SHA-256 of the time (Windows file time, rounded down to 5 minutes) and the token.</summary>
    private static string Signature()
    {
        long secs = (long)(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0 + _clockSkew) + 11644473600;
        secs -= secs % 300;
        var ticks = (decimal)secs * 10_000_000m;
        return Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(ticks.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + Token)));
    }

    private static string Timestamp() =>
        DateTime.UtcNow.ToString("ddd MMM dd yyyy HH:mm:ss 'GMT+0000 (Coordinated Universal Time)'", System.Globalization.CultureInfo.InvariantCulture);

    private static void CloseIfIdle()
    {
        if (_ws == null || Environment.TickCount64 - _lastUse < 60000) return;
        if (!Gate.Wait(0)) return;
        try { Drop(); }
        finally { Gate.Release(); }
    }

    private static void Drop()
    {
        var ws = _ws;
        _ws = null;
        if (ws == null) return;
        try { ws.Abort(); } catch { /* already gone */ }
        ws.Dispose();
    }
}

public sealed class NeuralVoiceException(string message) : Exception(message);
