using System.Text;
using NavaPlayer.Subtitles;
using Xunit;

namespace NavaPlayer.Tests;

public class SubtitleParserTests
{
    [Fact]
    public void Srt_cues_keep_their_times_and_text()
    {
        const string srt = "1\r\n00:00:01,500 --> 00:00:03,250\r\nHello there.\r\n\r\n2\r\n00:01:02,000 --> 00:01:04,000\r\nSecond <i>line</i>\r\nwraps here.\r\n";
        var cues = SubtitleParser.Parse(srt, ".srt");

        Assert.Equal(2, cues.Count);
        Assert.Equal(1.5, cues[0].Start, 3);
        Assert.Equal(3.25, cues[0].End, 3);
        Assert.Equal("Hello there.", cues[0].Text);
        Assert.Equal(62, cues[1].Start, 3);
        Assert.DoesNotContain("<i>", cues[1].Text);
        Assert.Contains("line", cues[1].Text);
    }

    [Fact]
    public void WebVtt_header_and_dot_milliseconds_are_understood()
    {
        const string vtt = "WEBVTT\n\n00:00:02.000 --> 00:00:04.500\nA line.\n\n00:05.000 --> 00:07.000\nShort times.\n";
        var cues = SubtitleParser.Parse(vtt, ".vtt");

        Assert.Equal(2, cues.Count);
        Assert.Equal(2, cues[0].Start, 3);
        Assert.Equal(4.5, cues[0].End, 3);
        Assert.Equal(5, cues[1].Start, 3);
        Assert.Equal("Short times.", cues[1].Text);
    }

    [Fact]
    public void Ass_dialogue_drops_override_tags()
    {
        const string ass = "[Script Info]\nTitle: x\n\n[Events]\nFormat: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text\n" +
                           "Dialogue: 0,0:00:01.00,0:00:02.50,Default,,0,0,0,,{\\an8}Top line\\Nsecond\n";
        var cues = SubtitleParser.Parse(ass, ".ass");

        var cue = Assert.Single(cues);
        Assert.Equal(1, cue.Start, 3);
        Assert.Equal(2.5, cue.End, 3);
        Assert.DoesNotContain("{", cue.Text);
        Assert.StartsWith("Top line", cue.Text);
        Assert.Contains("second", cue.Text);
    }

    [Fact]
    public void Srt_written_by_ToSrt_reads_back_the_same()
    {
        var cues = new List<SubtitleCue> { new(0.5, 2, "One"), new(3, 4.75, "دو") };
        var again = SubtitleParser.Parse(SubtitleParser.ToSrt(cues), ".srt");

        Assert.Equal(cues.Count, again.Count);
        for (int i = 0; i < cues.Count; i++)
        {
            Assert.Equal(cues[i].Start, again[i].Start, 3);
            Assert.Equal(cues[i].End, again[i].End, 3);
            Assert.Equal(cues[i].Text, again[i].Text);
        }
    }

    [Fact]
    public void Byte_order_marks_pick_the_encoding()
    {
        const string text = "1\n00:00:01,000 --> 00:00:02,000\nسلام\n";
        var utf8 = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(text)).ToArray();
        var utf16 = Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(text)).ToArray();

        Assert.Contains("سلام", SubtitleParser.DecodeBytes(utf8));
        Assert.Contains("سلام", SubtitleParser.DecodeBytes(utf16));
    }

    [Fact]
    public void Utf8_without_a_byte_order_mark_is_kept()
    {
        var bytes = Encoding.UTF8.GetBytes("Grüße — ¿Qué tal? سلام");
        Assert.Equal("Grüße — ¿Qué tal? سلام", SubtitleParser.DecodeBytes(bytes).TrimStart('﻿'));
    }

    [Fact]
    public void Garbage_gives_no_cues_rather_than_an_error()
    {
        Assert.Empty(SubtitleParser.Parse("this is not a subtitle file", ".srt"));
        Assert.Empty(SubtitleParser.Parse("", ".srt"));
    }
}
