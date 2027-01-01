using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using NavaPlayer.Controls;
using NavaPlayer.Services;

namespace NavaPlayer.Views;

/// <summary>The tools for the thing that plays: small window, bookmarks, clips, recording, lyrics.</summary>
public partial class PlayerPage
{
    // ------------------------------------------------------------------ small window

    private void OnPipButton(object sender, RoutedEventArgs e) => _window.TogglePip();

    /// <summary>The picture left for the small window, or came back.</summary>
    internal void OnPipChanged(bool open)
    {
        PipButton.Content = open ? Glyphs.BigWindow : Glyphs.SmallWindow;
        UpdateStates();
        LayoutSubtitles(false);
        ShowControls();
    }

    // ------------------------------------------------------------------ menus

    private static MenuItem Entry(string header, string? glyph, Action run, string? gesture = null, bool enabled = true, bool? check = null)
    {
        var item = new MenuItem { Header = header, InputGestureText = gesture ?? "", IsEnabled = enabled };
        if (glyph != null) item.Icon = new TextBlock { Text = glyph };
        if (check != null) { item.IsCheckable = true; item.IsChecked = check.Value; }
        item.Click += (_, _) => run();
        return item;
    }

    /// <summary>What can be done with the thing that plays; only what fits it (right click, and "More").</summary>
    private void AddMediaTools(ItemsControl menu)
    {
        if (!_vm.HasMedia) return;
        if (_vm.CanHaveLyrics) menu.Items.Add(LyricsMenu());
        if (_vm.CanBookmark) menu.Items.Add(BookmarksMenu());
        if (_vm.CanSaveClip) menu.Items.Add(Entry(_vm.IsAudioOnly ? L.T("ذخیرهٔ بخشی از آهنگ…", "Save a part of the song…") : L.T("ذخیرهٔ بخشی از فیلم…", "Save a clip…"), Glyphs.Scissors, () => OpenClipExport(), "Ctrl+Shift+S"));
        if (_vm.CanRecordLive || _vm.IsRecording) menu.Items.Add(Entry(_vm.IsRecording ? L.T("پایان ضبط", "Stop recording") : L.T("ضبط این پخش زنده", "Record this channel"), Glyphs.Record, _vm.ToggleLiveRecording, "Ctrl+R"));
        if (_vm.LastRecordingPath != null) menu.Items.Add(Entry(L.T("پوشهٔ ضبط‌ها", "Recordings folder"), Glyphs.Folder, _vm.OpenRecordingsFolder));
        menu.Items.Add(Entry(_window.PipOpen ? L.T("برگرداندن از پنجرهٔ کوچک", "Bring back from the small window") : L.T("پنجرهٔ کوچک", "Small window"), Glyphs.SmallWindow, _window.TogglePip, "Ctrl+M"));
    }

    private MenuItem BookmarksMenu()
    {
        var root = new MenuItem { Header = L.T("نشانک‌ها", "Bookmarks"), Icon = new TextBlock { Text = Glyphs.Bookmark } };
        bool here = _vm.Bookmarks.Any(b => Math.Abs(b.Time - _vm.Position) <= 1.5);
        root.Items.Add(Entry(here ? L.T("برداشتن نشانک این لحظه", "Remove this moment's bookmark") : L.T("نشانک در همین لحظه", "Bookmark this moment"), null, _vm.ToggleBookmarkAtCurrent, "Ctrl+B"));
        if (_vm.Bookmarks.Count > 0)
        {
            root.Items.Add(new Separator());
            foreach (var b in _vm.Bookmarks.Take(12)) root.Items.Add(Entry(MenuText(b.DisplayLine), null, () => _vm.Seek(b.Time)));
            root.Items.Add(new Separator());
            root.Items.Add(Entry(L.T("نشانک بعدی", "Next bookmark"), null, () => _vm.JumpToBookmark(1), "Ctrl+PageDown"));
            root.Items.Add(Entry(L.T("نشانک قبلی", "Previous bookmark"), null, () => _vm.JumpToBookmark(-1), "Ctrl+PageUp"));
        }
        root.Items.Add(Entry(L.T("همهٔ نشانک‌ها…", "All bookmarks…"), null, () => OpenBookmarks(), "Ctrl+Shift+B"));
        return root;
    }

    /// <summary>An underscore in a note is text, not an access key.</summary>
    private static string MenuText(string s) => (s.Length > 60 ? s[..58].TrimEnd() + "…" : s).Replace("_", "__");

    private MenuItem LyricsMenu()
    {
        var s = SettingsService.Current;
        var root = new MenuItem { Header = L.T("متن آهنگ", "Lyrics"), Icon = new TextBlock { Text = Glyphs.Lyrics } };
        root.Items.Add(Entry(L.T("نمایش متن", "Show the lyrics"), null, _vm.ToggleMusicLyrics, "Y", true, _vm.MusicLyricsOn));
        root.Items.Add(Entry(L.T("نمایش ترجمه زیر هر خط", "Show the translation under each line"), null, () => _vm.MusicLyricsBilingual = !_vm.MusicLyricsBilingual, null, true, _vm.MusicLyricsBilingual));
        root.Items.Add(new Separator());
        root.Items.Add(Entry(Fa.KeepTokens(L.T("افزودن فایل متن (LRC)…", "Add a lyrics file (LRC)…")), null, AddLyricsDialog));
        if (_vm.HasOwnLyrics) root.Items.Add(Entry(L.T("برداشتن متنی که افزوده‌ام", "Remove the lyrics I added"), null, _vm.RemoveOwnLyrics));
        root.Items.Add(new Separator());
        root.Items.Add(Entry(L.T("جستجوی متن در اینترنت (نام آهنگ به lrclib.net می‌رود)", "Look for lyrics online (sends the song's name to lrclib.net)"), null, () => _vm.SetOnlineLyrics(!s.OnlineLyrics), null, true, s.OnlineLyrics));
        root.Items.Add(Entry(L.T("ترجمهٔ متن در اینترنت (متن آهنگ به مترجم می‌رود)", "Translate the lyrics online (sends them to the translator)"), null, () => _vm.SetTranslateLyrics(!s.TranslateLyrics), null, true, s.TranslateLyrics));
        return root;
    }

    // ------------------------------------------------------------------ bookmarks and clips

    private BookmarksWindow? _bookmarksWindow;
    private ClipExportWindow? _clipWindow;

    public void OpenBookmarks(double? at = null)
    {
        if (!_vm.CanBookmark) { _vm.ToggleBookmarkAtCurrent(); return; } // says why not
        if (_bookmarksWindow is { IsLoaded: true }) { _bookmarksWindow.SetMoment(at); return; }
        _bookmarksWindow = new BookmarksWindow(_window, at);
        _bookmarksWindow.Closed += (_, _) => _bookmarksWindow = null;
        _bookmarksWindow.Show();
    }

    public void OpenClipExport()
    {
        if (!_vm.CanSaveClip)
        {
            _vm.ShowMessage(Glyphs.Scissors, !_vm.HasMedia ? L.T("اول چیزی را پخش کنید", "Play something first")
                : L.T("از این پخش نمی‌شود بخشی را ذخیره کرد؛ برای پخش زنده ضبط را بزنید", "A clip can't be taken from this. For live channels, use Record"));
            return;
        }
        if (_clipWindow is { IsLoaded: true }) { _clipWindow.Activate(); return; }
        _clipWindow = new ClipExportWindow(_window);
        _clipWindow.Closed += (_, _) => _clipWindow = null;
        _clipWindow.Show();
    }

    /// <summary>Right click on the seek bar: at this second, or on the mark under the pointer.</summary>
    private void OnSeekBarMenu(double time, BookmarkItem? mark)
    {
        if (!_vm.CanBookmark) return;
        var menu = new ContextMenu { FlowDirection = L.Flow, Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
        if (mark != null)
        {
            menu.Items.Add(Entry(L.T("پخش از این نشانک", "Play from this bookmark"), Glyphs.Play, () => _vm.Seek(mark.Time)));
            menu.Items.Add(Entry(L.T("تغییر یادداشت…", "Change the note…"), Glyphs.Code(0xE70F), () =>
            {
                if (BookmarksWindow.PromptText(_window, L.T("یادداشت نشانک", "Bookmark note"), mark.Label, L.T("ذخیره", "Save")) is { } text) _vm.RenameBookmark(mark, text);
            }));
            menu.Items.Add(Entry(L.T("حذف نشانک", "Delete the bookmark"), Glyphs.Bin, () => _vm.RemoveBookmark(mark)));
        }
        else menu.Items.Add(Entry(L.T("نشانک در ", "Bookmark at ") + Fa.Time(time, _vm.Duration >= 3600), Glyphs.Bookmark, () => OpenBookmarks(time)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Entry(L.T("همهٔ نشانک‌ها…", "All bookmarks…"), null, () => OpenBookmarks(), "Ctrl+Shift+B"));
        OpenMenu(menu);
    }

    // ------------------------------------------------------------------ recording

    private void OnRecordChip(object sender, MouseButtonEventArgs e)
    {
        _vm.ToggleLiveRecording();
        e.Handled = true;
    }

    // ------------------------------------------------------------------ lyrics

    private void OnLyricsOnline(object sender, RoutedEventArgs e) => _vm.SetOnlineLyrics(true);
    private void OnLyricsFile(object sender, RoutedEventArgs e) => AddLyricsDialog();
    private void OnAudioArtSize(object sender, SizeChangedEventArgs e) => LayoutMusic();

    public void AddLyricsDialog()
    {
        var dialog = new OpenFileDialog
        {
            Title = L.T("انتخاب متن آهنگ", "Choose the lyrics"),
            Filter = L.T("متن آهنگ", "Lyrics") + " (LRC, TXT)|*.lrc;*.txt",
        };
        if (dialog.ShowDialog(_window) == true) _ = _vm.ImportLyricsFileAsync(dialog.FileName);
    }

    /// <summary>
    /// The cover alone in the middle; with lyrics, cover and words side by side, and on a narrow window the words alone
    /// (the title stands in the top bar). Between the bars, so nothing runs under them.
    /// </summary>
    private void LayoutMusic()
    {
        double width = AudioArt.ActualWidth;
        bool words = _vm.ShowMusicLyricsPanel && width > 0;
        bool both = words && width >= 820;
        double half = Math.Round(width * 0.42);
        AudioCard.Visibility = words && !both ? Visibility.Collapsed : Visibility.Visible;
        // room for the way to get lyrics: the card stands between the bars, with a smaller cover on a low window
        bool hint = !words && HintFits;
        UpdateLyricsHint();
        const double above = 56, below = 176; // the two bars
        double cover = 190;
        if (hint)
        {
            AudioStack.Measure(new Size(Math.Max(0, width), double.PositiveInfinity));
            double rest = AudioStack.DesiredSize.Height - (double.IsNaN(AudioCover.Height) ? 190 : AudioCover.Height);
            cover = Math.Clamp(Math.Floor(AudioArt.ActualHeight - above - below - rest), 84, 190);
        }
        AudioCover.Width = AudioCover.Height = cover;
        AudioCard.Margin = hint ? new Thickness(0, above, 0, below) : !both ? new Thickness(0, 0, 0, 60) : L.En ? new Thickness(32, 0, width - half, 60) : new Thickness(width - half, 0, 32, 60);
        Lyrics.Visibility = words ? Visibility.Visible : Visibility.Collapsed;
        double top = 96, bottom = 150;
        Lyrics.Margin = !both ? new Thickness(24, top, 24, bottom) : L.En ? new Thickness(half + 16, top, 40, bottom) : new Thickness(40, top, half + 16, bottom);
    }

    private bool HintFits => _vm.CanHaveLyrics && _vm.MusicLyricsOn && !_vm.HasMusicLyrics && _vm.MusicLyricsStatus.Length > 0 && ActualHeight >= 560;

    /// <summary>"No lyrics" and the ways to get them: only while the controls are up, and never once lyrics are turned off.</summary>
    private void UpdateLyricsHint()
    {
        LyricsHint.Visibility = !HintFits ? Visibility.Collapsed : _controlsVisible ? Visibility.Visible : Visibility.Hidden; // hidden keeps its place, so nothing jumps
        LyricsOnlineButton.Visibility = LyricsHintNote.Visibility = SettingsService.Current.OnlineLyrics ? Visibility.Collapsed : Visibility.Visible;
    }
}
