using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using NavaPlayer.Services;

namespace NavaPlayer.Speech;

/// <summary>One recognizer file for the languages in its name ("en-fa"), as published: size and SHA-256 of the .gz.</summary>
public sealed record SpeechPack(string Id, long Size, string Sha256)
{
    public string[] Languages { get; } = Id.Split('-');
}

/// <summary>
/// The language packs of TinyASR (Apache-2.0), which writes down what is said on this computer: about 35 MB per
/// group of languages, fetched when the viewer asks for one. The addresses name one fixed revision, and every file
/// must match the checksum below before it is used.
/// </summary>
public static class SpeechPacks
{
    public const string Page = "https://huggingface.co/TelegramMessenger/TinyASR";
    private const string Files = Page + "/resolve/0b8ad96c026b90e3d47e20fa2b3d7b0c87a68239/models/";

    private static readonly SpeechPack LanguageFinder = new("tinylid.bin", 3877996, "40237963d6012b31ac8a62a3efe887f0a1a1a07ed6dd99bf0b3e48b739029876");
    private static readonly SpeechPack SpeechFinder = new("silero_vad.onnx", 1936861, "4f4fd094f7d05a852d037c5c190c91fd2c0b87047f4f788da63ad7322e7fbc13");

    /// <summary>The most watched languages first: a language in several packs is taken from the first one.</summary>
    public static readonly IReadOnlyList<SpeechPack> All = new SpeechPack[]
    {
        new("en-fa", 30111631, "026ec5da9f9eede7619f2c18e1fe2766a389dd6368f998572d2edc7cb9e36411"),
        new("en-es-it-pt", 32201841, "7f2dcfcf16abd076769291aff538afa48ae08697c1ec69b90c7b9896f28b2e20"),
        new("en-ru-uk", 33400935, "5215d4e6c90b9c119f1267862d83833ba5b6ea9c28c5df4ebefe4265e26f2f53"),
        new("fr-de", 32274593, "bad824503ae2250abab9004e36e863746e540209e01200a2294314e185a6b226"),
        new("ar", 31288180, "ab77dcb6a17fd2b4b0d0ecf1534f6b1147ab28dbabcd6e5a4c4340bdd5eeb4e3"),
        new("tr-az", 31313496, "8c24de3262e4615cb0734a32be7ebf9e48eaddf60d9a9bfd4f95d16bb0691a78"),
        new("ku", 36787158, "142e1985f19571e75761fecd7d40d27d67f6c21090e4245cdebbb28205b08ae8"),
        new("hi-mr-ur", 31845582, "e3e961db0dfb0fc7508b70015280a1e7aae97d5a458840ca08b7d475e59a94ed"),
        new("ja", 38764152, "a45ae9ceefd835f445129186d305162ee40a2c7603b2c8bd762e4a51cbb303d7"),
        new("ko", 37771646, "90628502ceb88b0d06f7d47a0d01f2a2c5be7ff5df940050c8a58837396a24f0"),
        new("zh", 37248428, "533cd1ccf30fc6f4e0308dfa81f80f0323bacc51a927c1850a24e7a8e176bb59"),
        new("yue", 39728127, "8e7cce5aed5c546930259bb7f0eb5073b72194c2a403775b5b30e00c32fec29e"),
        new("he", 37799563, "dcda824d137c690816796803af6dfccaab82beb3a1d9387e446803b12aa2d365"),
        new("fa", 35815690, "88dce8f9af55e337f325834222808017fe5764a35e5a8ac52375b4779808e71f"),
        new("tg", 36742394, "362f72d70df36b7c7dfeb78b440165d2c3035468dcb39eed0997aa371ebe2f69"),
        new("uz", 34192838, "28593eb4d94907077162a508c3953913e25ee1ae7e1c49888812e86e4a955546"),
        new("tk", 36778359, "17c8a03f92f6a80f3d20536fea81b685b8fe801f7b2226c767cf0f27fb27c967"),
        new("ka-hy", 36813389, "28977ea8f4dae34968e1bc8f717dc8c34773fdbad97e5991c4fa369e22e5d73b"),
        new("kk-ky", 37766858, "9af0bc3bb49824d7c5e02a9f81118b19d5d8984af75479a8ab18e8e0ccc7bd12"),
        new("tt-ba", 37754681, "3417ec872ce7cd9fff0935534a01d788d05b66d5c3e1b6c84f2b46d020442052"),
        new("nl-sv-no-da-is-af", 38278216, "f3953e13b986071c11fc333ae6d9ca973fc0a67e9364fb5203e4ac7082e8d234"),
        new("pl-cs-sk", 31813763, "66ecf9a7b787e9dc77e8b1eb56357e38f309101ea8c531825b34961f8da891fd"),
        new("ro-sq", 36809390, "3ded1e7a2330cf38ebabbf1521d90f91ab6f3c32fbf01be009910fc190546d91"),
        new("bg-sr-hr-bs-sl-mk", 36792910, "5a0818f88129b4ca15a6e5684901329a056661d9b8b8025d69ac8bb242d9d189"),
        new("el", 35845004, "d3f8672c1908d2bcc34c92ee33b32ea89deea0c0e94559b923d5b4a7f3cc2361"),
        new("hu-fi-et", 37774766, "1a9748a89206e1dd0d34111d36e9c26e6ce81118da9258287601adcaaebca353"),
        new("lt-lv", 36807639, "908d833e27a77289c20ff114b9567e45836d33eb7b79af037df649906b7d6991"),
        new("be", 36771925, "550c75a2e67f7d9a8f9a294a30d174ea3d4e6823035ce7905581f034c406f744"),
        new("id-ms", 31307736, "5f4dc3a9a59b4ffbac3dfcef3cbd487c1859cb3967f38c1400e7a85230ae7eac"),
        new("vi", 36794068, "57435cb0ccc03aabd571b15fe550dcb5474f7abc75d4e7f541aaa7d5cf6d25fe"),
        new("th-lo", 36804870, "0293cfe94a3a344c308365e348570427d6436f7bcc737da961d69eedc4c2b7d8"),
        new("en-km", 30127841, "3c967ecf85208ef859f8610084df306b844f01a82f072aeda1413f960774d590"),
        new("my", 35838550, "d0deec7b8c745e5f66424c3b98e745d300b0c5f881372a040216dfcbdffda7ce"),
        new("gu-bn-pa-si-or-as", 38290793, "5199fb8981ed019731d7baa1b078043607814b9c10ee76f0ef741a4583d9c83d"),
        new("bn", 35834382, "acf676cdf33b97072f83224a5af7af105f1a4d86d7e448b6a4afc5d387cba791"),
        new("ta-te-kn-ml", 38749394, "650a602c38c3472f0edc7aed79419fa059dc1b8887dc2e49e2333503add04853"),
        new("am", 36730123, "51a75b6df8bdc1b1d220015c5a9849499dfe63b8e1c59b7e9d4fa5777f6bb827"),
        new("mn", 36715471, "4ad0c074a4996f2e7de27a96504b5967fb53dc218b1c701c7c7b34d87f50f295"),
    };

    private static readonly Dictionary<string, (string Fa, string En)> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["en"] = ("انگلیسی", "English"), ["fa"] = ("فارسی", "Persian"), ["ar"] = ("عربی", "Arabic"), ["tr"] = ("ترکی استانبولی", "Turkish"),
        ["az"] = ("آذربایجانی", "Azerbaijani"), ["ku"] = ("کردی", "Kurdish"), ["ru"] = ("روسی", "Russian"), ["uk"] = ("اوکراینی", "Ukrainian"),
        ["es"] = ("اسپانیایی", "Spanish"), ["it"] = ("ایتالیایی", "Italian"), ["pt"] = ("پرتغالی", "Portuguese"), ["fr"] = ("فرانسوی", "French"),
        ["de"] = ("آلمانی", "German"), ["hi"] = ("هندی", "Hindi"), ["ur"] = ("اردو", "Urdu"), ["mr"] = ("مراتی", "Marathi"),
        ["ja"] = ("ژاپنی", "Japanese"), ["ko"] = ("کره‌ای", "Korean"), ["zh"] = ("چینی", "Chinese"), ["yue"] = ("کانتونی", "Cantonese"),
        ["he"] = ("عبری", "Hebrew"), ["tg"] = ("تاجیکی", "Tajik"), ["uz"] = ("ازبکی", "Uzbek"), ["tk"] = ("ترکمنی", "Turkmen"),
        ["hy"] = ("ارمنی", "Armenian"), ["ka"] = ("گرجی", "Georgian"), ["kk"] = ("قزاقی", "Kazakh"), ["ky"] = ("قرقیزی", "Kyrgyz"),
        ["tt"] = ("تاتاری", "Tatar"), ["ba"] = ("باشقیری", "Bashkir"), ["nl"] = ("هلندی", "Dutch"), ["sv"] = ("سوئدی", "Swedish"),
        ["no"] = ("نروژی", "Norwegian"), ["da"] = ("دانمارکی", "Danish"), ["is"] = ("ایسلندی", "Icelandic"), ["af"] = ("آفریکانس", "Afrikaans"),
        ["pl"] = ("لهستانی", "Polish"), ["cs"] = ("چکی", "Czech"), ["sk"] = ("اسلواکی", "Slovak"), ["ro"] = ("رومانیایی", "Romanian"),
        ["sq"] = ("آلبانیایی", "Albanian"), ["bg"] = ("بلغاری", "Bulgarian"), ["sr"] = ("صربی", "Serbian"), ["hr"] = ("کرواتی", "Croatian"),
        ["bs"] = ("بوسنیایی", "Bosnian"), ["sl"] = ("اسلوونیایی", "Slovenian"), ["mk"] = ("مقدونی", "Macedonian"), ["el"] = ("یونانی", "Greek"),
        ["hu"] = ("مجاری", "Hungarian"), ["fi"] = ("فنلاندی", "Finnish"), ["et"] = ("استونیایی", "Estonian"), ["lt"] = ("لیتوانیایی", "Lithuanian"),
        ["lv"] = ("لتونیایی", "Latvian"), ["be"] = ("بلاروسی", "Belarusian"), ["id"] = ("اندونزیایی", "Indonesian"), ["ms"] = ("مالایی", "Malay"),
        ["vi"] = ("ویتنامی", "Vietnamese"), ["th"] = ("تایلندی", "Thai"), ["lo"] = ("لائوسی", "Lao"), ["km"] = ("خمر", "Khmer"),
        ["my"] = ("برمه‌ای", "Burmese"), ["bn"] = ("بنگالی", "Bengali"), ["gu"] = ("گجراتی", "Gujarati"), ["pa"] = ("پنجابی", "Punjabi"),
        ["si"] = ("سینهالی", "Sinhala"), ["or"] = ("اودیا", "Odia"), ["as"] = ("آسامی", "Assamese"), ["ta"] = ("تامیلی", "Tamil"),
        ["te"] = ("تلوگو", "Telugu"), ["kn"] = ("کانارا", "Kannada"), ["ml"] = ("مالایالم", "Malayalam"), ["am"] = ("امهری", "Amharic"),
        ["mn"] = ("مغولی", "Mongolian"),
    };

    // ------------------------------------------------------------------ languages

    /// <summary>"uz-Latn" → "uz".</summary>
    public static string Plain(string? code) => (code ?? "").Split('-', '_')[0].ToLowerInvariant();

    public static string NameOf(string? code) => Names.TryGetValue(Plain(code), out var n) ? L.T(n.Fa, n.En) : code ?? "";

    /// <summary>Every language that can be heard, by its name in the interface language.</summary>
    public static IReadOnlyList<string> Languages { get; } = All.SelectMany(p => p.Languages).Distinct().ToList();

    public static SpeechPack? For(string? language) => All.FirstOrDefault(p => p.Languages.Contains(Plain(language)));

    /// <summary>"انگلیسی، فارسی".</summary>
    public static string LanguagesOf(SpeechPack pack) => string.Join(L.T("، ", ", "), pack.Languages.Select(NameOf));

    // ------------------------------------------------------------------ on this computer

    public static string Folder => AppPaths.SpeechDir;
    internal static string FileOf(SpeechPack pack) => Path.Combine(Folder, pack.Id + ".tzf");
    internal static string LanguageFinderFile => Path.Combine(Folder, LanguageFinder.Id);
    internal static string SpeechFinderFile => Path.Combine(Folder, SpeechFinder.Id);

    private static bool Common => File.Exists(LanguageFinderFile) && File.Exists(SpeechFinderFile);
    public static bool Has(SpeechPack pack) => Common && File.Exists(FileOf(pack));
    public static IReadOnlyList<SpeechPack> Installed => Common ? All.Where(p => File.Exists(FileOf(p))).ToList() : Array.Empty<SpeechPack>();

    /// <summary>The installed pack that knows a language.</summary>
    public static SpeechPack? InstalledFor(string? language) => Installed.FirstOrDefault(p => p.Languages.Contains(Plain(language)));

    /// <summary>What is still to be fetched for a pack, in bytes.</summary>
    public static long ToFetch(SpeechPack pack) => Missing(pack).Sum(f => f.Pack.Size);

    /// <summary>A pack came or went.</summary>
    public static event Action? Changed;

    private static List<(SpeechPack Pack, string Name, string File)> Missing(SpeechPack pack)
    {
        var need = new List<(SpeechPack, string, string)>();
        if (!File.Exists(SpeechFinderFile)) need.Add((SpeechFinder, SpeechFinder.Id, SpeechFinderFile));
        if (!File.Exists(LanguageFinderFile)) need.Add((LanguageFinder, LanguageFinder.Id, LanguageFinderFile));
        if (!File.Exists(FileOf(pack))) need.Add((pack, pack.Id + ".tzf", FileOf(pack)));
        return need;
    }

    public static void Remove(SpeechPack pack)
    {
        SpeechEngine.Release();
        File.Delete(FileOf(pack));
        if (Installed.Count == 0) { File.Delete(LanguageFinderFile); File.Delete(SpeechFinderFile); } // the two small files serve the packs only
        Log.Info("speech pack removed: " + pack.Id);
        Changed?.Invoke();
    }

    private static readonly SemaphoreSlim OneAtATime = new(1);

    /// <summary>
    /// Fetches what is missing for a pack. Each file is unpacked next to its place and only takes it once its
    /// checksum matches, so a broken or changed download never becomes a pack.
    /// </summary>
    public static async Task InstallAsync(SpeechPack pack, IProgress<double>? progress, CancellationToken ct)
    {
        await OneAtATime.WaitAsync(ct);
        try
        {
            var need = Missing(pack);
            long all = Math.Max(1, need.Sum(f => f.Pack.Size)), before = 0;
            foreach (var (file, name, target) in need)
            {
                long done = before;
                await FetchAsync(file, name, target, n => progress?.Report((double)(done + n) / all), ct);
                before += file.Size;
            }
        }
        finally { OneAtATime.Release(); }
        progress?.Report(1);
        Log.Info($"speech pack ready: {pack.Id}");
        Changed?.Invoke();
    }

    private static async Task FetchAsync(SpeechPack file, string name, string target, Action<long> got, CancellationToken ct)
    {
        string partial = target + ".part";
        try
        {
            var address = (Translation.TextEngine.TestBase("NAVA_SPEECH_BASE") ?? Files) + name + ".gz";
            using var response = await Net.Client.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var from = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            await using (var packed = new Counted(from, hash, file.Size, got))
            await using (var to = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true))
            {
                await using (var unpack = new GZipStream(packed, CompressionMode.Decompress, leaveOpen: true)) await unpack.CopyToAsync(to, 1 << 16, ct).ConfigureAwait(false);
                await packed.DrainAsync(ct).ConfigureAwait(false);
                if (packed.Total != file.Size) throw new InvalidDataException(L.T("دریافت کامل نشد", "The download was incomplete"));
            }
            if (!CryptographicOperations.FixedTimeEquals(hash.GetHashAndReset(), Convert.FromHexString(file.Sha256)))
                throw new InvalidDataException(L.T("فایل دریافت‌شده با نسخهٔ اصلی یکی نیست", "The downloaded file is not the original one"));
            File.Move(partial, target, overwrite: true);
        }
        finally { try { File.Delete(partial); } catch (IOException) { } }
    }

    /// <summary>Counts and hashes what comes in, gives up on a download that stands still, and never takes more than announced.</summary>
    private sealed class Counted(Stream from, IncrementalHash hash, long limit, Action<long> got) : Stream
    {
        private long _told;
        public long Total { get; private set; }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
            stall.CancelAfter(TimeSpan.FromSeconds(60));
            int n;
            try { n = await from.ReadAsync(buffer, stall.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new TimeoutException(L.T("دریافت متوقف شد", "The download stopped")); }
            Total += n;
            if (Total > limit) throw new InvalidDataException(L.T("فایل دریافت‌شده با نسخهٔ اصلی یکی نیست", "The downloaded file is not the original one"));
            hash.AppendData(buffer.Span[..n]);
            if (Total - _told > 100_000 || n == 0) got(_told = Total);
            return n;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => ReadAsync(buffer.AsMemory(offset, count), ct).AsTask();
        public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

        public async Task DrainAsync(CancellationToken ct) { var rest = new byte[4096]; while (await ReadAsync(rest, ct).ConfigureAwait(false) > 0) { } }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
