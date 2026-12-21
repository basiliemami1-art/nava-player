using System.IO;
using NavaPlayer.Services;

namespace NavaPlayer.Playback;

public sealed partial class PlayerViewModel
{
    private CancellationTokenSource? _folderOpenCts;
    public void OpenPaths(IEnumerable<string> paths, bool append = false)
    {
        _folderOpenCts?.Cancel();
        var files = paths.ToList();
        if (!files.Any(Directory.Exists)) { OpenPathsCore(files, append); return; }
        _ = OpenFoldersAsync(files, append);
    }
    private async Task OpenFoldersAsync(List<string> paths, bool append)
    {
        var cts = _folderOpenCts = new CancellationTokenSource();
        try
        {
            IsResolving = true; ResolvingText = L.T("در حال خواندن پوشه…", "Reading the folder…");
            var entries = await Task.Run(() =>
            {
                var result = new List<string>();
                foreach (var path in paths)
                {
                    cts.Token.ThrowIfCancellationRequested();
                    if (Directory.Exists(path)) result.AddRange(ExpandFolder(path, cts.Token)); else result.Add(path);
                }
                return result.Distinct(StringComparer.OrdinalIgnoreCase).Take(5000).ToList();
            }, cts.Token);
            if (cts.IsCancellationRequested) return;
            IsResolving = false; OpenPathsCore(entries, append);
            if (entries.Count == 0) Osd?.Invoke("\uE838", L.T("فایل قابل پخشی در پوشه پیدا نشد", "No playable file found in the folder"));
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!cts.IsCancellationRequested) { IsResolving = false; ErrorText = ex.Message; } Log.Warn("open folder: " + ex.Message); }
        finally { if (_folderOpenCts == cts) _folderOpenCts = null; cts.Dispose(); }
    }
}
