using System.Collections.ObjectModel;
using NavaPlayer.Controls;
using NavaPlayer.Services;

namespace NavaPlayer.Playback;

/// <summary>Scene bookmarks for the playing video or audio item, shown directly on the seek bar.</summary>
public sealed partial class PlayerViewModel
{
    public ObservableCollection<BookmarkItem> Bookmarks { get; } = new();

    public bool CanBookmark => HasMedia && !IsLive && Duration > 0 && _current?.Channel == null;

    private async void LoadBookmarksForCurrent()
    {
        ReloadBookmarks();
        OnPropertyChanged(nameof(CanBookmark));
        if (Bookmarks.Count > 0 || _current is not { Channel: null } item || IsLive) return;
        double length = Duration;
        try
        {
            if (await Task.Run(() => BookmarkService.AdoptMoved(item.Source, length)) && _current == item) ReloadBookmarks();
        }
        catch (Exception ex) { Log.Warn("bookmarks of a moved file: " + ex.GetType().Name); }
    }

    /// <summary>Default note for a new bookmark: the line being spoken, the chapter, or a number.</summary>
    public string SuggestBookmarkLabel(double atTime)
    {
        if (Math.Abs(atTime - Position) <= 1.5) // the line on screen belongs to this moment only
            foreach (var spoken in new[] { PersianText, OriginalText })
                if (!string.IsNullOrWhiteSpace(spoken))
                {
                    var line = spoken.Replace('\n', ' ').Trim();
                    return line.Length > 56 ? line[..54].TrimEnd() + "…" : line;
                }
        var ch = Chapters.LastOrDefault(c => c.Time <= atTime + 0.5);
        if (ch != null && !string.IsNullOrWhiteSpace(ch.Title)) return ch.Title;
        return L.T("صحنهٔ ", "Scene ") + Fa.Num(Bookmarks.Count + 1);
    }

    /// <summary>Marks this moment, or takes the mark away when there already is one here.</summary>
    public void ToggleBookmarkAtCurrent()
    {
        if (!CanBookmark)
        {
            Osd?.Invoke(Glyphs.Bookmark, HasMedia ? L.T("پخش زنده نشانک نمی‌پذیرد", "Live channels can't have bookmarks") : L.T("اول چیزی را پخش کنید", "Play something first"));
            return;
        }
        double time = Position;
        if (Bookmarks.FirstOrDefault(b => Math.Abs(b.Time - time) <= 1.5) is { } existing) RemoveBookmark(existing);
        else AddBookmark(time, SuggestBookmarkLabel(time));
    }

    public BookmarkItem? AddBookmark(double time, string? label)
    {
        if (!CanBookmark || _current == null) return null;
        time = Math.Clamp(time, 0, Math.Max(0, Duration));
        if (string.IsNullOrWhiteSpace(label)) label = SuggestBookmarkLabel(time);
        var added = BookmarkService.Add(_current.Source, time, label, Duration);
        ReloadBookmarks();
        Osd?.Invoke(Glyphs.Bookmark, L.T("نشانک گذاشته شد: ", "Bookmarked: ") + added.DisplayLine);
        return added;
    }

    public void RenameBookmark(BookmarkItem item, string newLabel)
    {
        if (_current != null && BookmarkService.Rename(_current.Source, item.Id, newLabel)) ReloadBookmarks();
    }

    public void RemoveBookmark(BookmarkItem item)
    {
        if (_current == null || !BookmarkService.Remove(_current.Source, item.Id)) return;
        ReloadBookmarks();
        Osd?.Invoke(Glyphs.Bin, L.T("نشانک برداشته شد: ", "Bookmark removed: ") + item.TimeText);
    }

    /// <summary>Puts back a list as it was (undo), or empties it.</summary>
    public void SetBookmarks(IReadOnlyList<BookmarkItem> items)
    {
        if (_current == null) return;
        BookmarkService.Replace(_current.Source, items);
        ReloadBookmarks();
    }

    /// <summary>The next (+1) or previous (−1) bookmark from here; after the last one the first again.</summary>
    public void JumpToBookmark(int direction)
    {
        if (Bookmarks.Count == 0)
        {
            Osd?.Invoke(Glyphs.Bookmark, L.T("این فیلم هنوز نشانکی ندارد (Ctrl+B)", "No bookmarks here yet (Ctrl+B)"));
            return;
        }
        var to = direction > 0 ? Bookmarks.FirstOrDefault(b => b.Time > Position + 0.75) ?? Bookmarks[0]
            : Bookmarks.LastOrDefault(b => b.Time < Position - 1.5) ?? Bookmarks[^1];
        Seek(to.Time);
        Osd?.Invoke(Glyphs.Bookmark, to.DisplayLine);
    }

    private void ReloadBookmarks()
    {
        Bookmarks.Clear();
        if (_current is not { Channel: null } item || IsLive) return;
        foreach (var b in BookmarkService.GetFor(item.Source)) Bookmarks.Add(b);
    }
}
