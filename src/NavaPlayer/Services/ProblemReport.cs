using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace NavaPlayer.Services;

/// <summary>
/// Settings › About › Report a problem: GitHub's bug report form (.github/ISSUE_TEMPLATE/bug.yml), with the
/// version, build and system filled in through the form's query parameters. Nothing is sent by Nava itself:
/// the viewer reads the form in the browser and decides what to post.
/// </summary>
public static class ProblemReport
{
    public const string NewIssue = "https://github.com/basiliemami1-art/nava-player/issues/new";

    /// <summary>The form's address with the known fields filled in. Field ids match bug.yml.</summary>
    public static string FormUrl(string version, bool installed, string system)
    {
        var q = new StringBuilder("?template=bug.yml");
        void Add(string id, string value) => q.Append('&').Append(id).Append('=').Append(Uri.EscapeDataString(value));
        Add("version", version);
        Add("build", installed ? "Installer" : "Portable ZIP");
        if (!string.IsNullOrWhiteSpace(system)) Add("system", system);
        return NewIssue + q;
    }

    /// <summary>"Windows 11 (10.0.26100), x64, NVIDIA GeForce RTX 3060".</summary>
    public static string SystemLine(Version os, Architecture arch, string gpu)
    {
        string name = os.Major == 10 && os.Build >= 22000 ? "Windows 11" : os.Major == 10 ? "Windows 10" : "Windows";
        var parts = new List<string> { $"{name} ({os.Major}.{os.Minor}.{os.Build})", arch.ToString().ToLowerInvariant() };
        if (!string.IsNullOrWhiteSpace(gpu)) parts.Add(gpu.Trim());
        return string.Join(", ", parts);
    }

    /// <summary>The last lines of the log. Addresses, paths and keys were already replaced when they were written.</summary>
    public static string LogTail(string file, int lines = 40)
    {
        try
        {
            if (!File.Exists(file)) return "";
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            var all = reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries);
            return string.Join("\n", all.TakeLast(lines).Select(l => l.TrimEnd('\r')));
        }
        catch (IOException) { return ""; }
        catch (UnauthorizedAccessException) { return ""; }
    }
}
