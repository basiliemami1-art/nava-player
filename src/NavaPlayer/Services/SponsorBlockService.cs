using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace NavaPlayer.Services;

public sealed record SkipSegment(double Start, double End, string Category)
{
    public string CategoryName => Category switch
    {
        "sponsor" => L.T("تبلیغ اسپانسر", "Sponsor ad"),
        "selfpromo" => L.T("تبلیغ خودِ سازنده", "Self-promotion"),
        "interaction" => L.T("درخواست لایک و سابسکرایب", "Like and subscribe request"),
        _ => L.T("بخش تبلیغاتی", "Promotional segment"),
    };
}

/// <summary>
/// SponsorBlock segments for a YouTube video. Uses the privacy-preserving endpoint: only the first
/// four hex characters of SHA-256(videoId) are sent and the matching video is picked locally.
/// </summary>
public static class SponsorBlockService
{
    private static readonly string[] Categories = { "sponsor", "selfpromo", "interaction" };
    private static readonly Dictionary<string, List<SkipSegment>> Cache = new();

    public static async Task<List<SkipSegment>> GetAsync(string videoId, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(videoId)) return new();
        lock (Cache) if (Cache.TryGetValue(videoId, out var hit)) return hit;

        var prefix = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(videoId)))[..4].ToLowerInvariant();
        var cats = Uri.EscapeDataString(JsonSerializer.Serialize(Categories));
        var url = $"https://sponsor.ajay.app/api/skipSegments/{prefix}?categories={cats}";
        var list = new List<SkipSegment>();
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(10));
            using var resp = await Net.Client.GetAsync(url, cts.Token);
            if (resp.IsSuccessStatusCode)
            {
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cts.Token));
                foreach (var v in doc.RootElement.EnumerateArray())
                {
                    if (v.GetProperty("videoID").GetString() != videoId) continue;
                    foreach (var s in v.GetProperty("segments").EnumerateArray())
                    {
                        if (s.TryGetProperty("actionType", out var at) && at.GetString() != "skip") continue;
                        var seg = s.GetProperty("segment");
                        double a = seg[0].GetDouble(), b = seg[1].GetDouble();
                        if (b - a >= 1) list.Add(new SkipSegment(a, b, s.GetProperty("category").GetString() ?? ""));
                    }
                }
            }
            // 404 = no segments for any video with this prefix.
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            Log.Info("sponsorblock: " + ex.Message);
            return list; // don't cache failures
        }
        list.Sort((x, y) => x.Start.CompareTo(y.Start));
        lock (Cache) Cache[videoId] = list;
        return list;
    }
}
