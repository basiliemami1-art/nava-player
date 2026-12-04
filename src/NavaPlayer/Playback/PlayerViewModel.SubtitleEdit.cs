using System.IO;
using System.Security.Cryptography;
using System.Text;
using NavaPlayer.Subtitles;
using NavaPlayer.Services;

namespace NavaPlayer.Playback;

public sealed partial class PlayerViewModel
{
    private static string EditedSubtitlePath(string source) => Path.Combine(AppPaths.DataDir, "subtitle-edits", Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source)))[..32] + ".srt");
    public async Task<List<SubtitleCue>?> ReadEditableSubtitlesAsync()
    {
        var item = _current;
        var track = SubtitleTracks.FirstOrDefault(t => t.IsSelected && t.IsText) ?? SubtitleTracks.FirstOrDefault(t => t.IsText);
        if (item == null || track == null) return null;
        if (track.ExternalFile is { } file && File.Exists(file)) return await Task.Run(() => SubtitleParser.ParseFile(file));
        if (item.Kind == MediaKind.File && CanReadNatively(item.Source, track)) return await ExtractNativeAsync(item.Source, track);
        if (item.Kind == MediaKind.File && track.FfIndex is int index) return await ExtractEmbeddedAsync(item.Source, index);
        return null;
    }
    public async Task ApplyEditedSubtitlesAsync(string mediaSource, IReadOnlyList<SubtitleCue> cues)
    {
        if (_current?.Source != mediaSource || !HasMedia) throw new InvalidOperationException(L.T("رسانه عوض شده است؛ ویرایش را ذخیره و روی رسانهٔ درست باز کنید.", "The media has changed; save the edit and open it on the right media."));
        var dir = Path.Combine(AppPaths.DataDir, "subtitle-edits"); Directory.CreateDirectory(dir);
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(mediaSource)))[..32];
        var file = Path.Combine(dir, key + ".srt");
        var text = SubtitleParser.ToSrt(cues.ToList());
        await File.WriteAllTextAsync(file + ".tmp", text, new UTF8Encoding(true));
        File.Move(file + ".tmp", file, true);
        if (_current?.Source != mediaSource) return;
        StopPersian(); SetSubDelay(0);
        var loaded = SubtitleTracks.FirstOrDefault(t => t.ExternalFile == file);
        if (loaded != null) { Mpv.Command("sub-reload", loaded.Id.ToString()); Mpv.SetString("sid", loaded.Id.ToString()); }
        else Mpv.Command("sub-add", file, "select", L.T("زیرنویس ویرایش‌شده", "Edited subtitles"));
        _current.OnlineSubFile = file;
        if (_historyEntry != null) { _historyEntry.SubtitleFiles = new() { file }; HistoryService.Save(); }
        Osd?.Invoke("\uE7F0", L.T("زیرنویس ویرایش‌شده اعمال و برای این رسانه ذخیره شد", "Edited subtitles applied and saved for this media"));
    }
}
