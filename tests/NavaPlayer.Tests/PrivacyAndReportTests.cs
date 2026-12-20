using System.IO;
using System.Runtime.InteropServices;
using NavaPlayer.Services;
using NavaPlayer.Subtitles;
using Xunit;

namespace NavaPlayer.Tests;

public class LogRedactionTests
{
    [Theory]
    [InlineData(@"could not open D:\Users\someone\Videos\film.mkv", @"D:\Users")]
    [InlineData("GET https://example.org/live/user/pass/123.ts failed", "example.org")]
    [InlineData("request with api_key=AIzaSyA1234567890 refused", "AIzaSy")]
    [InlineData("Authorization: Bearer abc.def.ghi", "abc.def")]
    public void Paths_addresses_and_keys_never_reach_the_log(string message, string secret)
    {
        var line = Log.Redact(message);

        Assert.DoesNotContain(secret, line, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("[private]", line);
    }

    [Fact]
    public void Plain_messages_pass_through_on_one_line()
    {
        Assert.Equal("decoder switched to d3d11va  after a reset", Log.Redact("decoder switched to d3d11va\r\nafter a reset"));
    }
}

public class ProblemReportTests
{
    [Fact]
    public void The_form_link_fills_the_bug_template_fields()
    {
        var url = ProblemReport.FormUrl("2.3.0", installed: true, "Windows 11 (10.0.26100), x64, GPU & co");

        Assert.StartsWith(ProblemReport.NewIssue + "?template=bug.yml", url);
        Assert.Contains("&version=2.3.0", url);
        Assert.Contains("&build=Installer", url);
        Assert.Contains("GPU%20%26%20co", url); // escaped, so it can't break the query
        Assert.Contains("&build=Portable%20ZIP", ProblemReport.FormUrl("2.3.0", installed: false, ""));
        Assert.DoesNotContain("system=", ProblemReport.FormUrl("2.3.0", installed: false, ""));
    }

    [Theory]
    [InlineData(26100, "Windows 11 (10.0.26100)")]
    [InlineData(19045, "Windows 10 (10.0.19045)")]
    public void The_system_line_names_the_Windows_version(int build, string expected)
    {
        var line = ProblemReport.SystemLine(new Version(10, 0, build), Architecture.X64, "  NVIDIA GeForce RTX 3060 ");
        Assert.Equal(expected + ", x64, NVIDIA GeForce RTX 3060", line);
    }

    [Fact]
    public void The_log_tail_keeps_only_the_last_lines()
    {
        var file = Path.Combine(Path.GetTempPath(), $"nava-tail-{Guid.NewGuid():N}.log");
        File.WriteAllLines(file, Enumerable.Range(1, 100).Select(i => $"line {i}"));
        try
        {
            var tail = ProblemReport.LogTail(file, 3).Split('\n');
            Assert.Equal(new[] { "line 98", "line 99", "line 100" }, tail);
            Assert.Equal("", ProblemReport.LogTail(file + ".missing"));
        }
        finally { File.Delete(file); }
    }
}

public class SdhCleanerTests
{
    [Fact]
    public void Sound_descriptions_are_removed_and_speech_kept()
    {
        var cleaned = SdhCleaner.Clean("[DOOR SLAMS]\nWhere were you?");
        Assert.DoesNotContain("DOOR", cleaned);
        Assert.Contains("Where were you?", cleaned);
    }

    [Fact]
    public void A_cue_that_was_only_a_sound_disappears()
    {
        var cues = new List<SubtitleCue> { new(1, 2, "(thunder rumbling)"), new(3, 4, "Run!") };
        var kept = SdhCleaner.Clean(cues);
        Assert.Equal("Run!", Assert.Single(kept).Text);
    }
}
