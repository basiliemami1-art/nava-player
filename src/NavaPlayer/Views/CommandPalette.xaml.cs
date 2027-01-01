using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using NavaPlayer.Controls;
using NavaPlayer.Interop;
using NavaPlayer.Playback;
using NavaPlayer.Services;

namespace NavaPlayer.Views;

/// <summary>One row of the quick-search palette: a command, a page, something watched, a channel — or a group header.</summary>
public sealed class PaletteItem
{
    public string Title { get; init; } = "";
    public string? Subtitle { get; init; }
    public string? Hint { get; init; }
    public string Glyph { get; init; } = "";
    /// <summary>The glyph is a character of the UI font ("فا", "✦", a channel's initial), not an icon.</summary>
    public bool TextGlyph { get; init; }
    /// <summary>Drawn on the accent gradient (the smart features).</summary>
    public bool Accent { get; init; }
    public string Group { get; init; } = "";
    public string Keywords { get; init; } = "";
    public Action? Run { get; init; }
    public bool IsHeader { get; init; }
    internal string Hay = "", TitleKey = "";
    /// <summary>The title's words and the keywords (English names of a command count like its title).</summary>
    internal string[] Names = Array.Empty<string>();
    internal int Score;

    private static readonly Brush Soft = Frozen(Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF));
    private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    public Visibility HeaderVisibility => IsHeader ? Visibility.Visible : Visibility.Collapsed;
    public Visibility ItemVisibility => IsHeader ? Visibility.Collapsed : Visibility.Visible;
    public FontFamily GlyphFont => (FontFamily)Application.Current.FindResource(TextGlyph ? "UiFont" : "IconFont");
    public double GlyphSize => TextGlyph ? (Glyph.Length > 1 ? 12.5 : 15) : 15;
    public Brush TileBrush => Accent ? (Brush)Application.Current.FindResource("AccentGradient") : Soft;
    public Brush GlyphBrush => Accent ? Brushes.White : (Brush)Application.Current.FindResource("Accent2");
}

/// <summary>
/// Ctrl+K: one box that finds everything — commands and switches, pages, what was watched, every TV
/// channel of the loaded source — in Persian or English, forgiving typos of ی/ي and ک/ك and even text
/// typed with the wrong keyboard layout ("jg,dcd,k" finds «تلویزیون»). A question goes to the video assistant,
/// a link is played, anything else can be searched on YouTube.
/// </summary>
public partial class CommandPalette : Window
{
    private readonly MainWindow _main;
    private readonly List<PaletteItem> _items;
    private bool _closing, _ran;

    private static readonly string GSmart = L.T("هوشمند", "Smart"), GNow = L.T("پخش فعلی", "Now playing"), GSound = L.T("صدا", "Sound"), GPicture = L.T("تصویر و زیرنویس", "Picture & subtitles"),
        GOpen = L.T("باز کردن و ابزار", "Open & tools"), GGo = L.T("رفتن به", "Go to"), GHistory = L.T("ادامهٔ تماشا", "Continue watching"), GTv = L.T("شبکه‌های تلویزیون", "TV channels"), GAsk = L.T("پیشنهاد", "Suggestions");

    public CommandPalette(MainWindow main)
    {
        InitializeComponent();
        _main = main;
        Owner = main;
        _items = BuildItems();
        foreach (var it in _items)
        {
            it.TitleKey = Norm(it.Title);
            it.Names = (it.TitleKey + " " + Norm(it.Keywords)).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            it.Hay = Norm(it.Title + " " + it.Subtitle + " " + it.Keywords + " " + it.Group);
        }
        Loaded += (_, _) => { Place(); Query.Focus(); };
        Filter();
    }

    /// <summary>Centred over the window, in its upper part.</summary>
    private void Place()
    {
        var hwnd = new WindowInteropHelper(_main).Handle;
        if (hwnd == IntPtr.Zero || !Win32.GetWindowRect(hwnd, out var r)) return;
        var mi = new Win32.MONITORINFO { cbSize = Marshal.SizeOf<Win32.MONITORINFO>() };
        if (Win32.GetMonitorInfo(Win32.MonitorFromWindow(hwnd, 2), ref mi))
        {
            r.Left = Math.Max(r.Left, mi.rcMonitor.Left);
            r.Top = Math.Max(r.Top, mi.rcMonitor.Top);
            r.Right = Math.Min(r.Right, mi.rcMonitor.Right);
            r.Bottom = Math.Min(r.Bottom, mi.rcMonitor.Bottom);
        }
        var dpi = VisualTreeHelper.GetDpi(_main);
        double left = r.Left / dpi.DpiScaleX, top = r.Top / dpi.DpiScaleY, width = (r.Right - r.Left) / dpi.DpiScaleX, height = (r.Bottom - r.Top) / dpi.DpiScaleY;
        Left = left + (width - ActualWidth) / 2;
        Top = top + Math.Max(30, height * 0.11);
    }

    // ------------------------------------------------------------------ what can be found

    private List<PaletteItem> BuildItems()
    {
        var w = _main;
        var vm = w.Vm;
        var list = new List<PaletteItem>();
        void Add(string group, string glyph, string title, string? sub, string? hint, string keys, Action run, bool text = false, bool accent = false) =>
            list.Add(new PaletteItem { Group = group, Glyph = glyph, Title = title, Subtitle = sub, Hint = hint, Keywords = keys, Run = run, TextGlyph = text, Accent = accent });
        void Player(Action a) { w.ShowPage("player"); a(); }
        void Drawer(string pane) => Player(() => w.Player.OpenDrawer(pane));

        // the smart features first
        Add(GSmart, "✦", L.T("دستیار هوشمند ویدیو", "Smart video assistant"), L.T("پرسیدن دربارهٔ همین ویدیو — با Gemini", "Ask about this video — with Gemini"), "G", "assistant ai gemini chat ask question هوش مصنوعی سوال", () => w.OpenAssistant(), text: true, accent: true);
        if (vm.HasMedia && !vm.IsAudioOnly)
            Add(GSmart, Glyphs.Code(0xE722), L.T("این صحنه را ببین", "Look at this scene"), L.T("Gemini تصویر همین لحظه را می‌بیند: چه کسی، چه چیزی، کجا — و نوشته‌هایش به فارسی", "Gemini looks at this very frame: who, what, where — and reads any text in it"), null,
                "vision look scene frame image who actor screenshot تصویر صحنه بازیگر", () => w.LookAtScene(), accent: true);
        if (vm.SkipLabel is { } skip)
            Add(GNow, Glyphs.Next, skip, L.T("پرش از تیتراژ یا خلاصه", "Skip the intro or recap"), "Enter", "skip intro credits recap تیتراژ رد", vm.SkipIntro);
        if (vm.HasMedia)
            Add(GSmart, "✦", L.T("تا اینجا چه گذشت؟", "What has happened so far?"), L.T("خلاصه تا همین لحظه، بی‌آنکه ادامه لو برود", "A recap up to this moment, with no spoilers"), null, "recap summary story so far خلاصه داستان", () => w.OpenAssistant(L.T("تا اینجا چه گذشت؟", "What has happened so far?")), text: true, accent: true);
        Add(GSmart, PlayerViewModel.DubGlyph, vm.AiDubOn ? L.T("خاموش کردن دوبلهٔ هوشمند", "Turn off AI voice-over") : L.T("دوبلهٔ هوشمند فارسی", "AI voice-over"), L.T("زیرنویس فارسی با صدای طبیعی ", "Translated subtitles in a natural voice: ") + vm.AiDubVoiceName, "Ctrl+D",
            "ai dub dubbing voice tts speech دوبله صدا گوینده هوش مصنوعی", () => Player(vm.ToggleAiDub), accent: true);
        Add(GSmart, L.T("فا", "CC"), vm.PersianOn ? L.T("خاموش کردن زیرنویس فارسی", "Turn off smart subtitles") : L.T("زیرنویس فارسی هوشمند", "Smart subtitles"), L.T("ترجمهٔ خودکار با ", "Automatic translation with ") + vm.PersianEngineName, "C",
            "persian farsi subtitle translate translation ترجمه زیرنویس", () => Player(vm.TogglePersian), text: true, accent: true);
        if (vm.CanHear)
            Add(GSmart, Glyphs.Code(0xE720), L.T("ساختن زیرنویس از روی صدا", "Make subtitles from the sound"), L.T("برای فیلم، کلیپ یا کانالی که زیرنویس ندارد", "For a film, clip or channel without subtitles"), "Shift+C",
                "speech to text transcribe captions hear listen sound subtitle زیرنویس صدا گفتار متن تبدیل", () => Player(vm.StartFromSound), accent: true);
        if (NavaPlayer.Speech.SpeechEngine.Available)
            Add(GSmart, Glyphs.Code(0xF2B7), L.T("زبان گفتار و بسته‌های زبان…", "Spoken language and language packs…"), L.T("برای ساختن زیرنویس از روی صدا", "For making subtitles from the sound"), null,
                "speech language pack download tinyasr زبان گفتار بسته دانلود", () => w.OpenSpeechPack());
        foreach (var v in NeuralVoice.Persian)
            if (v.Id != vm.AiDubVoice)
                Add(GSmart, PlayerViewModel.DubGlyph, L.T("گویندهٔ دوبله: ", "Voice-over voice: ") + v.Name + " (" + v.Gender + ")", L.T("صدای دوبلهٔ هوشمند", "AI voice-over voice"), null, "voice speaker narrator گوینده صدا " + v.Id,
                    () => { vm.SetAiDubVoice(v.Id); vm.ShowMessage(PlayerViewModel.DubGlyph, L.T("گویندهٔ دوبله: ", "Voice-over voice: ") + v.Name); });

        if (vm.HasMedia)
        {
            Add(GNow, vm.IsPaused ? Glyphs.Play : Glyphs.Pause, vm.IsPaused ? L.T("ادامهٔ پخش", "Resume") : L.T("مکث", "Pause"), vm.Title, "Space", "play pause resume پخش توقف", vm.PlayPause);
            Add(GNow, Glyphs.FullScreen, w.IsFullscreen ? L.T("خروج از تمام‌صفحه", "Exit full screen") : L.T("تمام‌صفحه", "Full screen"), null, "F", "fullscreen full screen", () => Player(w.ToggleFullscreen));
            if (vm.NextItem is { } next) Add(GNow, Glyphs.Next, L.T("بعدی", "Next"), next.Title, "N", "next", vm.Next);
            Add(GNow, Glyphs.Code(0xE722), L.T("عکس از تصویر", "Screenshot"), null, "S", "screenshot snapshot capture", vm.Screenshot);
            foreach (var sp in new[] { 1.0, 1.25, 1.5, 2.0 })
                if (Math.Abs(vm.Speed - sp) > 0.01)
                    Add(GNow, Glyphs.Code(0xEC4A), sp == 1 ? L.T("سرعت عادی", "Normal speed") : L.T("سرعت ", "Speed ") + Fa.Num(sp, "0.##") + "×", null, sp == 1 ? "Backspace" : null, "speed playback rate سرعت تند", () => vm.SetSpeed(sp));
            Add(GNow, Glyphs.Moon, L.T("تایمر خواب", "Sleep timer"), L.T("خاموشی خودکار بعد از چند دقیقه یا پایان قسمت", "Stop automatically after some minutes or at the end of the episode"), "T", "sleep timer خواب", vm.CycleSleepTimer);
            Add(GNow, Glyphs.Code(0xE8FD), L.T("فهرست پخش", "Play queue"), null, "Ctrl+L", "playlist queue", () => Drawer("playlist"));
            Add(GNow, Glyphs.Code(0xE946), L.T("اطلاعات رسانه", "Media info"), null, "I", "info details media", () => Drawer("info"));
            if (vm.CanBookmark)
            {
                Add(GNow, Glyphs.Bookmark, L.T("نشانک گذاشتن روی همین لحظه", "Bookmark this moment"), null, "Ctrl+B", "bookmark mark scene نشانه صحنه", () => vm.ToggleBookmarkAtCurrent());
                Add(GNow, Glyphs.Bookmark, L.T("نشانک‌های این فیلم", "Bookmarks"), null, "Ctrl+Shift+B", "bookmarks scenes list نشانک", () => Player(() => w.Player.OpenBookmarks()));
            }
            if (vm.CanSaveClip) Add(GNow, Glyphs.Scissors, vm.IsAudioOnly ? L.T("ذخیرهٔ بخشی از آهنگ", "Save a part of the song") : L.T("ذخیرهٔ بخشی از فیلم", "Save a clip"), vm.IsAudioOnly ? null : L.T("ویدیو، GIF یا فقط صدا، با زیرنویس روی تصویر", "Video, GIF or only the sound, with subtitles on the picture"), "Ctrl+Shift+S",
                "clip gif cut export share برش کلیپ گیف", () => Player(() => w.Player.OpenClipExport()));
            if (vm.CanRecordLive || vm.IsRecording) Add(GNow, Glyphs.Record, vm.IsRecording ? L.T("پایان ضبط", "Stop recording") : L.T("ضبط این پخش زنده", "Record this channel"), null, "Ctrl+R", "record dvr recording ضبط", vm.ToggleLiveRecording);
            if (!w.IsFullscreen) Add(GNow, Glyphs.SmallWindow, L.T("پنجرهٔ کوچک روی برنامه‌های دیگر", "Small window above other programs"), null, "Ctrl+M", "pip picture in picture mini floating small شناور", w.TogglePip);
            if (vm.CanHaveLyrics)
            {
                Add(GNow, Glyphs.Lyrics, vm.MusicLyricsOn ? L.T("پنهان کردن متن آهنگ", "Hide the lyrics") : L.T("نمایش متن آهنگ", "Show the lyrics"), null, "Y", "lyrics words karaoke lrc شعر متن", () => Player(vm.ToggleMusicLyrics));
                Add(GNow, Glyphs.Lyrics, L.T("افزودن فایل متن آهنگ (LRC)", "Add a lyrics file (LRC)"), null, null, "lyrics lrc file import شعر", () => Player(w.Player.AddLyricsDialog));
            }
            Add(GNow, Glyphs.Code(0xE71A), L.T("توقف پخش", "Stop playback"), null, "Ctrl+Del", "stop", vm.Stop);
        }

        Add(GSound, Glyphs.Speaker, L.T("وضوح گفتار (تقویت دیالوگ)", "Dialogue clarity (dialogue boost)"), null, "E", "dialogue boost voice clarity speech", vm.CycleDialogueBoost);
        Add(GSound, Glyphs.Moon, L.T("یکسان‌سازی صدا / حالت شب", "Volume leveling / night mode"), null, "Q", "loudness normalize night mode compressor", vm.CycleLoudnessMode);
        Add(GSound, Glyphs.Code(0xE8D6), L.T("صدا: ترک‌ها، اکولایزر، خروجی", "Audio: tracks, equalizer, output"), null, null, "audio track equalizer eq output device", () => Drawer("audio"));
        Add(GSound, Glyphs.Code(0xE7F5), L.T("هم‌زمان‌سازی دوبله از نسخهٔ دیگر", "Sync a dub from another copy"), L.T("از لینک یا فایل", "From a link or a file"), "Ctrl+Shift+D", "dub dubbed audio sync link file دوبله صدا", () => w.OpenDubSearch());
        Add(GPicture, Glyphs.Code(0xE790), L.T("تصویر: کیفیت، رنگ، نسبت", "Picture: quality, color, aspect"), null, null, "video picture quality color aspect hdr", () => Drawer("video"));
        Add(GPicture, Glyphs.Quality, L.T("ارتقای کارتون و انیمه: خودکار", "Cartoon & anime upscaling: auto"), "Anime4K", "Ctrl+4", "anime4k upscale cartoon انیمه کارتون", () => vm.SetAnime4KMode("auto"));
        Add(GPicture, Glyphs.Quality, L.T("ارتقای کارتون و انیمه: خاموش", "Cartoon & anime upscaling: off"), "Anime4K", "Ctrl+0", "anime4k off", () => vm.SetAnime4KMode("off"));
        Add(GPicture, Glyphs.Code(0xE7F0), L.T("زیرنویس‌ها و ظاهر زیرنویس فارسی", "Subtitles and translated subtitle appearance"), null, null, "subtitles tracks appearance size", () => Drawer("subs"));
        Add(GPicture, Glyphs.Code(0xE721), L.T("جستجوی زیرنویس فارسی در اینترنت", "Search subtitles online"), null, "Ctrl+Shift+F", "subtitle search download subscene", () => w.OpenSubtitleSearch());

        Add(GOpen, Glyphs.Code(0xE8E5), L.T("باز کردن فایل", "Open file"), null, "Ctrl+O", "open file", () => w.Player.OpenFileDialog());
        Add(GOpen, Glyphs.Code(0xE8B7), L.T("باز کردن پوشه", "Open folder"), null, "Ctrl+Shift+O", "open folder", () => w.Player.OpenFolderDialog());
        Add(GOpen, Glyphs.Code(0xE71B), L.T("پخش لینک", "Play a link"), null, "Ctrl+U", "url link stream", () => w.OpenUrlDialog());
        Add(GOpen, Glyphs.Server, L.T("سرورهای شبکه", "Network servers"), L.T("فیلم‌ها و آهنگ‌های Jellyfin، Emby و WebDAV", "Films and songs on Jellyfin, Emby and WebDAV"), "Ctrl+Shift+N", "server network jellyfin emby webdav nas nextcloud synology dlna سرور شبکه", () => w.OpenServers());
        Add(GOpen, Glyphs.Phone, L.T("کنترل با گوشی", "Phone remote"), L.T("کد QR برای وصل شدن گوشی", "QR code to connect your phone"), null, "remote phone mobile qr ریموت", () => Player(w.Player.ShowRemote));
        Add(GOpen, Glyphs.Code(0xE718), w.Topmost ? L.T("برداشتن «همیشه رو»", "Turn off “Always on top”") : L.T("همیشه رو", "Always on top"), null, "Ctrl+T", "always on top pin topmost", w.ToggleTopmost);

        Add(GGo, Glyphs.Code(0xE80F), L.T("خانه", "Home"), null, null, "home library کتابخانه", () => w.ShowPage("home"));
        Add(GGo, Glyphs.Code(0xE8B9), L.T("کتابخانهٔ فیلم و سریال", "Movie & series library"), null, null, "library folders movies series کتابخانه پوشه", () => w.ShowPage("library"));
        Add(GGo, Glyphs.Code(0xE8D6), L.T("موسیقی و آلبوم‌ها", "Music & albums"), null, null, "music albums artists playlists موسیقی خواننده آلبوم پلی لیست", () => w.ShowPage("music"));
        Add(GGo, Glyphs.Play, L.T("پخش‌کننده", "Player"), null, null, "player", () => w.ShowPage("player"));
        Add(GGo, Glyphs.Code(0xE7F4), L.T("تلویزیون آنلاین", "Live TV"), null, null, "tv live iptv channels تلویزیون", () => w.ShowPage("tv"));
        Add(GGo, Glyphs.Code(0xE787), L.T("جدول پخش برنامه‌ها", "TV guide"), L.T("راهنمای تلویزیون (EPG)", "Program schedule (EPG)"), null, "guide epg schedule برنامه", () => { w.ShowPage("tv"); w.LiveTv?.ShowTab("guide"); });
        Add(GGo, Glyphs.Code(0xE8B2), L.T("فیلم‌های تلویزیون اینترنتی", "IPTV movies"), null, null, "vod movies فیلم", () => { w.ShowPage("tv"); w.LiveTv?.ShowTab("vod"); });
        Add(GGo, Glyphs.Code(0xE8A9), L.T("سریال‌های تلویزیون اینترنتی", "IPTV series"), null, null, "series سریال", () => { w.ShowPage("tv"); w.LiveTv?.ShowTab("series"); });
        Add(GGo, Glyphs.Code(0xE714), L.T("یوتیوب", "YouTube"), null, null, "youtube", () => w.ShowPage("youtube"));
        Add(GGo, Glyphs.Code(0xE713), L.T("تنظیمات", "Settings"), null, "Ctrl+,", "settings options preferences gemini key کلید", () => w.ShowPage("settings"));

        foreach (var h in HistoryService.Items.OrderByDescending(h => h.LastPlayed).Take(60))
        {
            var entry = h;
            double pct = h.Duration > 0 ? Math.Clamp(h.Position / h.Duration, 0, 1) : 0;
            var sub = (pct > 0.02 ? Fa.Num(Math.Round(pct * 100)) + L.T("٪ دیده شده، ", "% watched · ") : "") + When(h.LastPlayed);
            var glyph = h.Kind == "youtube" ? Glyphs.Code(0xE714) : h.Kind == "url" ? Glyphs.Globe : Glyphs.Code(0xE8B2);
            Add(GHistory, glyph, h.ShownTitle, sub, null, h.Title + " " + Path.GetFileName(h.Source), async () =>
            {
                w.ShowPage("player");
                if (entry.Kind != "file") _ = vm.OpenUrlAsync(entry.Source);
                else if (await w.FindFileAsync(entry.Source)) vm.OpenPaths(new[] { entry.Source });
            });
        }

        if (w.LiveTv?.PaletteChannels() is { } pc)
            foreach (var row in pc.Rows)
            {
                var r = row;
                Add(GTv, r.Initial, r.CleanName, r.NowText.Length > 0 ? r.NowText : r.Channel.Group, r.NumberText, r.Name + " " + r.Channel.Group + " " + r.Country,
                    () => { w.ShowPage("tv"); w.LiveTv?.TuneChannel(pc.SourceKey, r.Channel.Key, fullScreen: true); }, text: true);
            }
        return list;
    }

    private static string When(DateTime t)
    {
        var d = (DateTime.Today - t.Date).Days;
        return d switch { 0 => L.T("امروز", "Today"), 1 => L.T("دیروز", "Yesterday"), < 7 => Fa.Digits(d.ToString()) + L.T(" روز پیش", " days ago"), _ => Fa.Digits(t.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture)) };
    }

    // ------------------------------------------------------------------ searching

    private void OnQueryChanged(object sender, TextChangedEventArgs e) => Filter();

    private void Filter()
    {
        var raw = Query.Text.Trim();
        var q = Norm(raw);
        LayoutNote.Visibility = Visibility.Collapsed;
        List<PaletteItem> found;
        if (q.Length == 0) found = Suggestions();
        else
        {
            found = Match(q);
            if (found.Count == 0 && SwapLayout(raw) is { } swapped && Norm(swapped) is { Length: > 0 } sq && sq != q)
            {
                found = Match(sq);
                if (found.Count > 0)
                {
                    LayoutNote.Text = L.T("منظورتان «", "Did you mean “") + swapped + L.T("» بود", "”?");
                    LayoutNote.Visibility = Visibility.Visible;
                }
            }
            found = Grouped(found.Take(60));
            Prepend(found, raw, q);
        }
        Results.ItemsSource = found;
        Empty.Visibility = found.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Results.Visibility = found.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        SelectNext(-1, +1);
    }

    /// <summary>With nothing typed: the smart features, what plays, the last things watched, the pages.</summary>
    private List<PaletteItem> Suggestions() => Grouped(_items.Where(i => i.Group == GSmart || i.Group == GNow || i.Group == GGo)
        .Concat(_items.Where(i => i.Group == GHistory).Take(5)));

    private List<PaletteItem> Match(string q)
    {
        var tokens = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var hits = new List<PaletteItem>();
        foreach (var it in _items)
        {
            int s = Score(it, tokens, q);
            if (s <= 0) continue;
            it.Score = s;
            hits.Add(it);
        }
        if (hits.Count == 0 && q.Length >= 3)
            foreach (var it in _items)
                if (Subsequence(it.TitleKey, q)) { it.Score = 1; hits.Add(it); }
        return hits.OrderByDescending(i => i.Score).ToList();
    }

    private static int Score(PaletteItem it, string[] tokens, string q)
    {
        int score = 0;
        foreach (var t in tokens)
        {
            // a letter or two only counts at the start of a word ("q" must not find "queue")
            int i = t.Length <= 2 ? WordStart(it.Hay, t) : it.Hay.IndexOf(t, StringComparison.Ordinal);
            if (i < 0) return 0;
            score += i == 0 || it.Hay[i - 1] == ' ' ? 10 : 4;
            if (it.Names.Any(n => n.StartsWith(t, StringComparison.Ordinal))) score += 6;
        }
        if (it.TitleKey.StartsWith(q, StringComparison.Ordinal) || (tokens.Length == 1 && it.Names.Any(n => n.StartsWith(q, StringComparison.Ordinal)))) score += 20;
        if (it.TitleKey == q) score += 30;
        if (it.Group == GSmart) score += 3; // a tie goes to the smart features
        if (it.Group == GTv) score -= 2;    // thousands of channels must not bury the commands
        return Math.Max(score, 1);
    }

    private static int WordStart(string hay, string t)
    {
        for (int i = hay.IndexOf(t, StringComparison.Ordinal); i >= 0; i = hay.IndexOf(t, i + 1, StringComparison.Ordinal))
            if (i == 0 || hay[i - 1] == ' ') return i;
        return -1;
    }

    private static bool Subsequence(string hay, string q)
    {
        int j = 0;
        foreach (var ch in hay) if (j < q.Length && ch == q[j]) j++;
        return j == q.Length;
    }

    /// <summary>The best group first, each group under its header, items in score order.</summary>
    private static List<PaletteItem> Grouped(IEnumerable<PaletteItem> items)
    {
        var list = new List<PaletteItem>();
        foreach (var g in items.GroupBy(i => i.Group))
        {
            list.Add(new PaletteItem { IsHeader = true, Title = g.Key });
            list.AddRange(g);
        }
        return list;
    }

    /// <summary>A link to play, a question for the assistant, a YouTube search — offered for what was typed.</summary>
    private void Prepend(List<PaletteItem> found, string raw, string q)
    {
        var w = _main;
        var extra = new List<PaletteItem>();
        bool url = Uri.TryCreate(raw, UriKind.Absolute, out var u) && (u.Scheme is "http" or "https" or "rtmp" or "rtsp" or "magnet")
                   || raw.StartsWith("www.", StringComparison.OrdinalIgnoreCase);
        if (url)
            extra.Add(new PaletteItem
            {
                Group = GAsk, Glyph = Glyphs.Code(0xE71B), Title = L.T("پخش این لینک", "Play this link"), Subtitle = raw, Hint = "Enter",
                Run = () => { w.ShowPage("player"); _ = w.Vm.OpenUrlAsync(raw.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? "https://" + raw : raw); },
            });
        bool question = raw.EndsWith('?') || raw.EndsWith('؟') || q.Split(' ').Length >= 3
                        || QuestionWords.Any(qw => q.StartsWith(qw + " ", StringComparison.Ordinal));
        var ask = new PaletteItem
        {
            Group = GAsk, Glyph = "✦", TextGlyph = true, Accent = true, Title = L.T("از دستیار بپرس: «", "Ask the assistant: “") + raw + L.T("»", "”"),
            Subtitle = w.Vm.HasMedia ? L.T("Gemini از روی گفت‌وگوهای همین ویدیو جواب می‌دهد", "Gemini answers from this video's dialogue") : L.T("اول یک ویدیو پخش کنید", "Play a video first"),
            Run = () => w.OpenAssistant(raw),
        };
        if (!url && w.Vm.HasMedia && (question || found.Count == 0)) extra.Add(ask);
        if (!url && raw.Length >= 2)
            extra.Add(new PaletteItem
            {
                Group = GAsk, Glyph = Glyphs.Code(0xE714), Title = L.T("جستجو در یوتیوب: «", "Search YouTube: “") + raw + L.T("»", "”"),
                Run = () => w.OpenYouTube("https://www.youtube.com/results?search_query=" + Uri.EscapeDataString(raw)),
            });
        if (extra.Count == 0) return;
        // a question or a link comes first; a YouTube search after what was found
        var first = extra.Where(e => e.Title.StartsWith(L.T("پخش", "Play")) || (question && e == ask)).ToList();
        var last = extra.Except(first).ToList();
        if (first.Count > 0) found.InsertRange(0, new[] { new PaletteItem { IsHeader = true, Title = GAsk } }.Concat(first));
        if (last.Count > 0) found.AddRange(new[] { new PaletteItem { IsHeader = true, Title = first.Count > 0 ? L.T("بیشتر", "More") : GAsk } }.Concat(last));
    }

    private static readonly string[] QuestionWords =
        { "چه", "چرا", "چطور", "چگونه", "کی", "کجا", "کدام", "آیا", "این", "اون", "who", "what", "why", "how", "when", "where", "is", "does" };

    // ------------------------------------------------------------------ text

    /// <summary>Lower case, one spelling of the Arabic/Persian letters, no diacritics or zero-width joiners, Latin digits.</summary>
    public static string Norm(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length);
        bool space = false;
        foreach (var c0 in s.ToLowerInvariant())
        {
            char c = c0 switch
            {
                'ي' or 'ى' => 'ی', 'ك' => 'ک', 'ة' => 'ه', 'أ' or 'إ' or 'آ' or 'ٱ' => 'ا', 'ؤ' => 'و', 'ئ' => 'ی',
                '‌' or '‍' or '_' or '-' or '.' or '·' or ':' or '/' or '|' or '«' or '»' or '(' or ')' => ' ',
                _ => c0,
            };
            if (c is >= 'ً' and <= 'ٟ' or 'ٰ' or 'ـ') continue;
            if (char.IsDigit(c)) c = (char)('0' + (int)char.GetNumericValue(c));
            if (char.IsWhiteSpace(c)) { if (!space && sb.Length > 0) sb.Append(' '); space = true; continue; }
            space = false;
            sb.Append(c);
        }
        return sb.ToString().TrimEnd();
    }

    private const string LatinKeys = "qwertyuiop[]asdfghjkl;'zxcvbnm,";
    private const string PersianKeys = "ضصثقفغعهخحجچشسیبلاتنمکگظطزرذدپو";

    /// <summary>The same keys on the other keyboard layout ("jg,dcd,k" ↔ «تلویزیون»); null when nothing changes.</summary>
    public static string? SwapLayout(string s)
    {
        int latin = s.Count(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z'), persian = s.Count(c => PersianKeys.Contains(c));
        if (latin == 0 && persian == 0) return null;
        bool toPersian = latin >= persian;
        var sb = new StringBuilder(s.Length);
        foreach (var c in s)
        {
            int i = toPersian ? LatinKeys.IndexOf(char.ToLowerInvariant(c)) : PersianKeys.IndexOf(c);
            sb.Append(i < 0 ? c : toPersian ? PersianKeys[i] : LatinKeys[i]);
        }
        var r = sb.ToString();
        return r == s ? null : r;
    }

    // ------------------------------------------------------------------ keys and choosing

    private void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape: e.Handled = true; Close(); break;
            case Key.Down: e.Handled = true; SelectNext(Results.SelectedIndex, +1); break;
            case Key.Up: e.Handled = true; SelectNext(Results.SelectedIndex, -1); break;
            case Key.PageDown: e.Handled = true; SelectNext(Math.Min(Results.Items.Count - 1, Results.SelectedIndex + 7), +1); break;
            case Key.PageUp: e.Handled = true; SelectNext(Math.Max(0, Results.SelectedIndex - 7), -1); break;
            case Key.Enter: e.Handled = true; if (Results.SelectedItem is PaletteItem it) RunItem(it); break;
        }
    }

    /// <summary>The next row in a direction that is not a header.</summary>
    private void SelectNext(int from, int dir)
    {
        int n = Results.Items.Count;
        for (int i = from + dir; i >= 0 && i < n; i += dir)
        {
            if (Results.Items[i] is PaletteItem { IsHeader: false })
            {
                Results.SelectedIndex = i;
                Results.ScrollIntoView(Results.Items[i]);
                if (dir < 0 && i > 0 && Results.Items[i - 1] is PaletteItem { IsHeader: true } h) Results.ScrollIntoView(h);
                return;
            }
        }
    }

    private void OnResultClick(object sender, MouseButtonEventArgs e)
    {
        var d = e.OriginalSource as DependencyObject;
        while (d != null && d is not ListBoxItem) d = VisualTreeHelper.GetParent(d);
        if (d is ListBoxItem { DataContext: PaletteItem it }) RunItem(it);
    }

    private void RunItem(PaletteItem it)
    {
        if (it.IsHeader || it.Run == null || _ran) return;
        _ran = true; // one choice per opening (a click and Enter together must not run it twice)
        Log.Info("palette: " + it.Title);
        var run = it.Run;
        Close();
        _main.Dispatcher.BeginInvoke(run, DispatcherPriority.Input);
    }

    private void OnDeactivated(object? sender, EventArgs e)
    {
        if (MainWindow.IsTestMode && !_closing) Log.Info("palette: closed by losing focus to '" + ForegroundTitle() + "'");
        if (!_closing) Close();
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr h, StringBuilder s, int n);

    private static string ForegroundTitle()
    {
        var sb = new StringBuilder(256);
        GetWindowText(GetForegroundWindow(), sb, sb.Capacity);
        return sb.ToString();
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        _closing = true;
        base.OnClosing(e);
    }

    /// <summary>Test hook: types a query and logs what is listed.</summary>
    public void TestQuery(string q)
    {
        Query.Text = q;
        var rows = Results.Items.OfType<PaletteItem>().Take(14).Select(i => i.IsHeader ? "## " + i.Title : $"{i.Title} | {i.Subtitle} | {i.Hint}");
        Log.Info($"palette '{q}' note='{(LayoutNote.Visibility == Visibility.Visible ? LayoutNote.Text : "")}' selected='{(Results.SelectedItem as PaletteItem)?.Title}':\n  " + string.Join("\n  ", rows));
    }

    public void TestEnter() { if (Results.SelectedItem is PaletteItem it) RunItem(it); }
}
