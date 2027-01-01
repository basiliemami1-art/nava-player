using System.Net.Http;
using System.Text;
using System.Text.Json;
using NavaPlayer.Services;

namespace NavaPlayer.Translation;

/// <summary>
/// Free Google Translate endpoints (the same ones the Chrome extension uses). No key needed;
/// quality is "machine" but latency is ~200 ms, which is what makes instant display possible.
/// </summary>
public static class GoogleTranslator
{
    private const string BatchUrl = "https://translate.googleapis.com/translate_a/t?client=dict-chrome-ex";
    private const string SingleUrl = "https://translate.googleapis.com/translate_a/single?client=gtx&dt=t";
    public const int MaxCharsPerRequest = 4500;

    public static async Task<string[]> TranslateAsync(IReadOnlyList<string> texts, string sl, string tl, CancellationToken ct)
    {
        if (texts.Count == 0) return Array.Empty<string>();
        if (TestAnswer is { } test) return await test(texts, ct);
        try
        {
            return await BatchAsync(texts, sl, tl, ct);
        }
        catch (OperationCanceledException) { throw; }
        catch (HttpRequestException ex) when (ex.StatusCode == null) { throw; } // no connection: line by line would only fail once per line
        catch (Exception ex)
        {
            Log.Warn("google batch failed, falling back to single: " + ex.Message);
            return await SingleAllAsync(texts, sl, tl, ct);
        }
    }

    /// <summary>For the automated checks: answers in place of the site.</summary>
    internal static Func<IReadOnlyList<string>, CancellationToken, Task<string[]>>? TestAnswer;

    /// <summary>
    /// The site could not be reached or did not want to answer now (no internet, a filter page, too many requests):
    /// the same lines will go through later. False for a reply that is about these lines.
    /// </summary>
    public static bool IsOutage(Exception ex) => ex switch
    {
        HttpRequestException { StatusCode: null } => true,
        HttpRequestException { StatusCode: { } status } => (int)status is 403 or 407 or 408 or 429 or 451 or >= 500,
        OperationCanceledException or TimeoutException or System.IO.IOException or JsonException => true, // the request's own time limit; a page of a filter instead of the reply
        _ => false,
    };

    private static async Task<string[]> BatchAsync(IReadOnlyList<string> texts, string sl, string tl, CancellationToken ct)
    {
        var url = $"{BatchUrl}&sl={Uri.EscapeDataString(sl)}&tl={Uri.EscapeDataString(tl)}";
        var body = string.Join("&", texts.Select(t => "q=" + Uri.EscapeDataString(t)));
        using var req = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/x-www-form-urlencoded"),
        };
        using var res = await Net.Client.SendAsync(req, ct);
        if (!res.IsSuccessStatusCode) throw new HttpRequestException("Google Translate HTTP " + (int)res.StatusCode, null, res.StatusCode);
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
        var root = doc.RootElement;

        if (texts.Count == 1)
        {
            if (root.ValueKind == JsonValueKind.String) return new[] { root.GetString()! };
            if (root.ValueKind == JsonValueKind.Array && root.GetArrayLength() > 0)
            {
                var first = root[0];
                if (first.ValueKind == JsonValueKind.Array && first.GetArrayLength() > 0 && first[0].ValueKind == JsonValueKind.String) return new[] { first[0].GetString()! };
                if (first.ValueKind == JsonValueKind.String) return new[] { first.GetString()! };
            }
            throw new InvalidOperationException("invalid google response");
        }

        if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() != texts.Count)
            throw new InvalidOperationException("incomplete google response");
        var outArr = new string[texts.Count];
        int i = 0;
        foreach (var el in root.EnumerateArray())
        {
            var v = el.ValueKind == JsonValueKind.Array ? el[0] : el;
            if (v.ValueKind != JsonValueKind.String) throw new InvalidOperationException("incomplete google response");
            outArr[i++] = v.GetString()!;
        }
        return outArr;
    }

    private static async Task<string[]> SingleAllAsync(IReadOnlyList<string> texts, string sl, string tl, CancellationToken ct)
    {
        var outArr = new string[texts.Count];
        using var gate = new SemaphoreSlim(4);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Exception? failure = null;
        try
        {
            await Task.WhenAll(texts.Select(async (t, i) =>
            {
                await gate.WaitAsync(stop.Token);
                try { outArr[i] = await SingleAsync(t, sl, tl, stop.Token); }
                catch (Exception ex) when (!stop.IsCancellationRequested) { failure ??= ex; stop.Cancel(); throw; } // refused once: the rest would be too
                finally { gate.Release(); }
            }));
        }
        catch (Exception) when (failure != null && !ct.IsCancellationRequested) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure); }
        return outArr;
    }

    private static async Task<string> SingleAsync(string text, string sl, string tl, CancellationToken ct)
    {
        var url = $"{SingleUrl}&sl={Uri.EscapeDataString(sl)}&tl={Uri.EscapeDataString(tl)}&q={Uri.EscapeDataString(text)}";
        using var res = await Net.Client.GetAsync(url, ct);
        if (!res.IsSuccessStatusCode) throw new HttpRequestException("Google Translate HTTP " + (int)res.StatusCode, null, res.StatusCode);
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Array || root[0].ValueKind != JsonValueKind.Array)
            throw new InvalidOperationException("invalid google response");
        var sb = new StringBuilder();
        foreach (var seg in root[0].EnumerateArray())
            if (seg.ValueKind == JsonValueKind.Array && seg.GetArrayLength() > 0 && seg[0].ValueKind == JsonValueKind.String)
                sb.Append(seg[0].GetString());
        return sb.ToString();
    }
}
