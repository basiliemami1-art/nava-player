using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using NavaPlayer.Services;

namespace NavaPlayer.Playback;

/// <summary>
/// Writing a new video, sound or picture file without ever harming one that is already there: the film itself is
/// refused as the target, and everything is written under another name first and takes the chosen name at the end.
/// </summary>
internal static class SafeOutput
{
    /// <summary>True when both names lead to the same file, also through a link, a short name or a mapped drive.</summary>
    public static bool SameFile(string? a, string? b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
        try
        {
            a = LocalPath(a);
            b = LocalPath(b);
            if (a == null || b == null) return false;
            if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return true;
            return File.Exists(a) && File.Exists(b) && Id(a) is { } x && Id(b) is { } y && x == y;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return false; }
    }

    private static string? LocalPath(string path)
    {
        if (Uri.TryCreate(path, UriKind.Absolute, out var u) && !Path.IsPathRooted(path)) return u.IsFile ? Path.GetFullPath(u.LocalPath) : null;
        return Path.GetFullPath(path);
    }

    private static (uint Volume, ulong File)? Id(string path)
    {
        using var h = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return GetFileInformationByHandle(h, out var i) ? (i.VolumeSerialNumber, (ulong)i.FileIndexHigh << 32 | i.FileIndexLow) : null;
    }

    /// <summary>Throws when <paramref name="output"/> is one of the files being read.</summary>
    public static void Refuse(string output, params string?[] sources)
    {
        if (sources.Any(s => SameFile(output, s)))
            throw new InvalidOperationException(L.T("این نام، خود همین فیلم یا آهنگ است؛ نام دیگری انتخاب کنید تا فایل اصلی سالم بماند.",
                "That name is the file being played. Choose another name so the original stays intact."));
    }

    /// <summary>
    /// Runs <paramref name="write"/> with a name beside <paramref name="output"/> and gives the result that name when it
    /// succeeded. After a failure or a cancel nothing is left behind, and a file already there is as it was.
    /// </summary>
    public static T Write<T>(string output, Func<string, T> write)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(output))!;
        Directory.CreateDirectory(dir);
        // the same ending: the writers choose the file format by it
        var part = Path.Combine(dir, ".nava-" + Guid.NewGuid().ToString("N")[..8] + Path.GetExtension(output));
        try
        {
            var result = write(part);
            File.Move(part, output, overwrite: true);
            return result;
        }
        finally
        {
            try { File.Delete(part); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("temporary file stays: " + ex.GetType().Name); }
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)] // the times are pairs of 32-bit numbers
    private struct ByHandle
    {
        public uint FileAttributes;
        public long CreationTime, LastAccessTime, LastWriteTime;
        public uint VolumeSerialNumber, FileSizeHigh, FileSizeLow, NumberOfLinks, FileIndexHigh, FileIndexLow;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out ByHandle info);
}
