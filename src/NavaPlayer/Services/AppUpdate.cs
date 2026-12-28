using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NavaPlayer.Services;

/// <summary>One downloadable file of a release. <see cref="Sha256"/> comes from GitHub's asset digest (lower-case hex).</summary>
internal sealed record UpdatePackage(string Name, string Url, long Size, string? Sha256)
{
    /// <summary>Nava can download, verify and use this file itself (GitHub published its SHA-256).</summary>
    public bool Verifiable => Sha256 != null;
    public bool IsProgram => Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
}

internal sealed record AppUpdate(Version Version, UpdatePackage? Installer, UpdatePackage? Portable)
{
    private const string Repo = "basiliemami1-art/nava-player";
    public const string Releases = "https://github.com/" + Repo + "/releases";
    public static readonly Version Current = new(typeof(AppUpdate).Assembly.GetName().Version!.ToString(3));
    private const long MaxPackageSize = 1L << 30;
    private static readonly HttpClient Client = new(new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(15),
        MaxResponseContentBufferSize = 1024 * 1024
    };
    // Downloads follow GitHub's redirect to its asset host by hand (see DownloadAsync). There is no overall
    // timeout (the user cancels); a stalled read is cut off after a minute.
    private static readonly HttpClient Downloads = new(new SocketsHttpHandler
    {
        UseCookies = false,
        AllowAutoRedirect = false,
        ConnectTimeout = TimeSpan.FromSeconds(20),
        AutomaticDecompression = System.Net.DecompressionMethods.None,
    })
    { Timeout = Timeout.InfiniteTimeSpan };

    public static async Task<AppUpdate> CheckAsync()
    {
        // The same repository publishes Nava for Android under tags of its own (android-v…). Should one of those, or
        // anything else, ever stand as "latest", the newest Windows release is looked up in the list instead.
        string latest = await AskAsync("releases/latest").ConfigureAwait(false);
        return IsForWindows(latest) ? Parse(latest) : ParseNewest(await AskAsync("releases?per_page=30").ConfigureAwait(false));
    }

    private static async Task<string> AskAsync(string what)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Repo}/{what}");
        request.Headers.UserAgent.ParseAdd("NavaPlayer/" + Current);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        using var response = await Client.SendAsync(request).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync().ConfigureAwait(false);
    }

    /// <summary>A release of the Windows app has a tag of the form v1.2.3 and nothing else.</summary>
    private static bool IsWindowsTag(string? tag) =>
        tag is { Length: > 1 } && Version.TryParse(tag.AsSpan(1), out var v) && v.Build >= 0 && v.Revision < 0 && tag == $"v{v}";

    internal static bool IsForWindows(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return IsWindowsTag(doc.RootElement.GetProperty("tag_name").GetString());
    }

    /// <summary>The highest stable Windows version in a list of releases, whatever stands beside it.</summary>
    internal static AppUpdate ParseNewest(string json)
    {
        using var doc = JsonDocument.Parse(json);
        JsonElement? best = null;
        Version? highest = null;
        foreach (var release in doc.RootElement.EnumerateArray())
        {
            string? tag = release.GetProperty("tag_name").GetString();
            if (!IsWindowsTag(tag) || release.GetProperty("draft").GetBoolean() || release.GetProperty("prerelease").GetBoolean()) continue;
            var version = Version.Parse(tag.AsSpan(1));
            if (highest is null || version > highest) (highest, best) = (version, release);
        }
        return best is { } newest ? Parse(newest) : throw new InvalidDataException("No Windows release was found.");
    }

    internal static AppUpdate Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return Parse(doc.RootElement);
    }

    private static AppUpdate Parse(JsonElement release)
    {
        string? tag = release.GetProperty("tag_name").GetString();
        if (release.GetProperty("draft").GetBoolean() || release.GetProperty("prerelease").GetBoolean()
            || !IsWindowsTag(tag))
            throw new InvalidDataException();
        var version = Version.Parse(tag.AsSpan(1));

        // Only offer known packages from this repository. Never launch an API-supplied URL.
        UpdatePackage? Package(string name)
        {
            string url = $"{Releases}/download/{tag}/{name}";
            foreach (var asset in release.GetProperty("assets").EnumerateArray())
            {
                if (asset.GetProperty("name").GetString() != name || asset.GetProperty("state").GetString() != "uploaded"
                    || asset.GetProperty("browser_download_url").GetString() != url) continue;
                long size = asset.GetProperty("size").GetInt64();
                if (size is <= 0 or > MaxPackageSize) return null;
                string? sha = null;
                if (asset.TryGetProperty("digest", out var digest) && digest.ValueKind == JsonValueKind.String)
                {
                    // A digest in any other form means a malformed release: offer nothing rather than guess.
                    var m = Regex.Match(digest.GetString()!, "^sha256:([0-9a-fA-F]{64})$");
                    if (!m.Success) return null;
                    sha = m.Groups[1].Value.ToLowerInvariant();
                }
                return new UpdatePackage(name, url, size, sha);
            }
            return null;
        }
        return new(version, Package($"NavaPlayer-Setup-{version}.exe"), Package($"NavaPlayer-Portable-{version}.zip"));
    }

    // ------------------------------------------------------------------ download & install

    /// <summary>Where verified downloads are kept (per user, inside Nava's data folder).</summary>
    internal static string DownloadDir => AppPaths.Ensure(Path.Combine(AppPaths.DataDir, "updates"));

    /// <summary>Nava runs from an Inno Setup installation (not from an unpacked ZIP).</summary>
    internal static bool IsInstalled => File.Exists(Path.Combine(AppPaths.AppDir, "unins000.exe"));

    internal static bool IsTrustedHost(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort
        && (uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
            || uri.Host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Downloads <paramref name="package"/>, checks its size and SHA-256 against what GitHub published and, for the
    /// installer, its Authenticode signature. Returns the verified file's path; nothing unverified is kept.
    /// </summary>
    internal static async Task<string> DownloadAsync(UpdatePackage package, IProgress<double>? progress, CancellationToken ct)
    {
        if (package.Sha256 is not { } expectedHex) throw new InvalidOperationException("The release did not publish a checksum for " + package.Name);
        var expected = Convert.FromHexString(expectedHex);
        string dir = DownloadDir;
        foreach (var old in Directory.EnumerateFiles(dir))
            try { if (!Path.GetFileName(old).Equals(package.Name, StringComparison.OrdinalIgnoreCase)) File.Delete(old); }
            catch (IOException) { } catch (UnauthorizedAccessException) { }

        string target = Path.Combine(dir, package.Name);
        if (File.Exists(target) && new FileInfo(target).Length == package.Size && await HashMatchesAsync(target, expected, ct).ConfigureAwait(false))
        {
            Verify(package, target);
            progress?.Report(1);
            return target; // downloaded earlier and still intact
        }

        string partial = target + "." + Guid.NewGuid().ToString("N")[..8] + ".partial";
        try
        {
            var uri = new Uri(package.Url);
            HttpResponseMessage response;
            for (int hop = 0; ; hop++)
            {
                if (!IsTrustedHost(uri)) throw new InvalidDataException("Unexpected download host: " + uri.Host);
                using var request = new HttpRequestMessage(HttpMethod.Get, uri);
                request.Headers.UserAgent.ParseAdd("NavaPlayer/" + Current);
                response = await Downloads.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } next)
                {
                    response.Dispose();
                    if (hop >= 5) throw new InvalidDataException("Too many redirects.");
                    uri = next.IsAbsoluteUri ? next : new Uri(uri, next);
                    continue;
                }
                break;
            }
            using (response)
            {
                response.EnsureSuccessStatusCode();
                if (response.Content.Headers.ContentLength is { } announced && announced != package.Size)
                    throw new InvalidDataException("The download size does not match the release.");
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                await using var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using (var file = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true))
                {
                    var buffer = new byte[1 << 16];
                    long total = 0;
                    double lastReport = -1;
                    while (true)
                    {
                        using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
                        stall.CancelAfter(TimeSpan.FromSeconds(60));
                        int read = await source.ReadAsync(buffer, stall.Token).ConfigureAwait(false);
                        if (read == 0) break;
                        total += read;
                        if (total > package.Size) throw new InvalidDataException("The download is larger than the release says.");
                        hash.AppendData(buffer, 0, read);
                        await file.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                        double fraction = (double)total / package.Size;
                        if (fraction - lastReport >= 0.005) { progress?.Report(fraction); lastReport = fraction; }
                    }
                    if (total != package.Size) throw new InvalidDataException("The download was incomplete.");
                    file.Flush(true);
                }
                if (!CryptographicOperations.FixedTimeEquals(hash.GetHashAndReset(), expected))
                    throw new InvalidDataException("The downloaded file does not match the checksum GitHub published.");
            }
            File.Move(partial, target, true);
            try { Verify(package, target); }
            catch { try { File.Delete(target); } catch (IOException) { } throw; }
            progress?.Report(1);
            Log.Info($"update: {package.Name} downloaded and verified");
            return target;
        }
        finally
        {
            try { File.Delete(partial); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static async Task<bool> HashMatchesAsync(string path, byte[] expected, CancellationToken ct)
    {
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, useAsync: true);
        return CryptographicOperations.FixedTimeEquals(await SHA256.HashDataAsync(file, ct).ConfigureAwait(false), expected);
    }

    /// <summary>
    /// A signed installer must carry a valid signature. An unsigned one is accepted only while this copy of Nava
    /// is unsigned too: once releases are signed, an unsigned "update" is refused.
    /// </summary>
    private static void Verify(UpdatePackage package, string path)
    {
        if (!package.IsProgram) return;
        var update = Authenticode.Check(path);
        if (update == Authenticode.Result.Invalid) throw new InvalidDataException("The installer's digital signature is not valid.");
        if (update == Authenticode.Result.Unsigned && Environment.ProcessPath is { } self && Authenticode.Check(self) == Authenticode.Result.Valid)
            throw new InvalidDataException("This copy of Nava is signed, but the downloaded installer is not.");
    }

    /// <summary>Starts the verified installer quietly; it closes Nava, updates it and opens it again.</summary>
    internal static void StartInstaller(string installer)
    {
        var psi = new ProcessStartInfo(installer)
        {
            UseShellExecute = true, // lets Windows ask for permission when Nava is installed for all users
            WorkingDirectory = Path.GetDirectoryName(installer)!,
        };
        foreach (var arg in new[] { "/SP-", "/SILENT", "/SUPPRESSMSGBOXES", "/NOCANCEL", "/NORESTART", "/CLOSEAPPLICATIONS", "/NAVARELAUNCH" })
            psi.ArgumentList.Add(arg);
        Process.Start(psi);
        Log.Info("update: installer started");
    }
}

/// <summary>Authenticode check through WinVerifyTrust (no UI; revocation data from the local cache only).</summary>
internal static partial class Authenticode
{
    internal enum Result { Valid, Unsigned, Invalid }

    private static readonly Guid GenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
    private const int TRUST_E_NOSIGNATURE = unchecked((int)0x800B0100);

    [StructLayout(LayoutKind.Sequential)]
    private struct WinTrustFileInfo
    {
        public uint cbStruct;
        public IntPtr pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinTrustData
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData;
        public IntPtr pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
        public IntPtr pSignatureSettings;
    }

    [LibraryImport("wintrust.dll")]
    private static partial int WinVerifyTrust(IntPtr hwnd, ref Guid action, ref WinTrustData data);

    internal static Result Check(string path)
    {
        IntPtr pathPtr = Marshal.StringToCoTaskMemUni(Path.GetFullPath(path));
        IntPtr filePtr = Marshal.AllocCoTaskMem(Marshal.SizeOf<WinTrustFileInfo>());
        try
        {
            Marshal.StructureToPtr(new WinTrustFileInfo { cbStruct = (uint)Marshal.SizeOf<WinTrustFileInfo>(), pcwszFilePath = pathPtr }, filePtr, false);
            var data = new WinTrustData
            {
                cbStruct = (uint)Marshal.SizeOf<WinTrustData>(),
                dwUIChoice = 2,            // WTD_UI_NONE
                fdwRevocationChecks = 0,   // WTD_REVOKE_NONE
                dwUnionChoice = 1,         // WTD_CHOICE_FILE
                pFile = filePtr,
                dwStateAction = 1,         // WTD_STATEACTION_VERIFY
                dwProvFlags = 0x1000,      // WTD_CACHE_ONLY_URL_RETRIEVAL
            };
            var action = GenericVerifyV2;
            int hr = WinVerifyTrust(IntPtr.Zero, ref action, ref data);
            data.dwStateAction = 2;        // WTD_STATEACTION_CLOSE
            WinVerifyTrust(IntPtr.Zero, ref action, ref data);
            return hr == 0 ? Result.Valid : hr == TRUST_E_NOSIGNATURE ? Result.Unsigned : Result.Invalid;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return Result.Invalid;
        }
        finally
        {
            Marshal.FreeCoTaskMem(filePtr);
            Marshal.FreeCoTaskMem(pathPtr);
        }
    }
}
