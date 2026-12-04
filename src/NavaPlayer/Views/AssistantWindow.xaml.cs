using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using NavaPlayer.Interop;
using NavaPlayer.Playback;
using NavaPlayer.Services;
using NavaPlayer.Translation;

namespace NavaPlayer.Views;

/// <summary>
/// The video assistant: Gemini answers questions about what plays — "what happened so far?", "what was
/// that joke?", the characters, useful words for learning the language, chapters — from the subtitle
/// lines heard up to now, never beyond (no spoilers). Answers stream in as they are written and every
/// time they cite ([12:05]) is a link that jumps there. A window of its own: the player overlay can't
/// take typing.
/// </summary>
public partial class AssistantWindow : Window
{
    private readonly MainWindow _main;
    private readonly List<(bool User, string Text)> _turns = new();
    private readonly DispatcherTimer _clock;
    private CancellationTokenSource? _cts;
    private PlaylistItem? _item;
    private bool _busy;

    private sealed record QuickAsk(string Label, string Prompt, bool Whole, bool Chapters = false, bool Look = false);
    /// <summary>The picture on screen goes with the next question.</summary>
    private bool _attachFrame;

    private static readonly QuickAsk[] Quick =
    {
        new(L.T("این صحنه را ببین", "Look at this scene"), L.T("به این تصویر از همین لحظهٔ ویدیو نگاه کن و بگو چه می‌بینی: چه کسی یا چه چیزی در تصویر است و چه می‌گذرد. اگر بازیگر، شخصیت، مکان یا اثر مشهوری را می‌شناسی نامش را بگو (اگر مطمئن نیستی، همین را بگو). هر نوشته‌ای در تصویر هست را به فارسی ترجمه کن.", "Look at this frame from the current moment of the video and say what you see: who or what is in the picture and what's going on. If you recognize a famous actor, character, place or work, name it (if you're not sure, say so). Translate any text in the picture."), false, Look: true),
        new(L.T("تا اینجا چه گذشت؟", "What has happened so far?"), L.T("تا همین لحظه چه گذشته است؟ اول در دو سه جمله جمع‌بندی کن، بعد رویدادها یا نکته‌های اصلی را به ترتیب زمان، هر کدام با زمانش، فهرست کن. از بعد از این لحظه هیچ چیز نگو.", "What has happened up to this moment? First sum it up in two or three sentences, then list the main events or points in time order, each with its timestamp. Say nothing about anything after this moment."), false),
        new(L.T("این صحنه چه خبر است؟", "What's going on in this scene?"), L.T("در همین دو سه دقیقهٔ اخیر چه گذشت و منظور گوینده‌ها چه بود؟ اگر شوخی، کنایه، اصطلاح یا اشارهٔ فرهنگی‌ای بود که برای بینندهٔ فارسی‌زبان روشن نیست، کوتاه توضیح بده.", "What happened in the last two or three minutes, and what did the speakers mean? If there was a joke, an innuendo, an idiom or a cultural reference that may not be clear to the viewer, explain it briefly."), false),
        new(L.T("شخصیت‌ها", "Characters"), L.T("شخصیت‌ها یا گوینده‌هایی که تا اینجا دیده یا شنیده شده‌اند چه کسانی‌اند، چه رابطه‌ای با هم دارند و هر کدام چه نقشی دارد؟ فقط تا همین لحظه.", "Who are the characters or speakers seen or heard so far, how are they related, and what role does each play? Only up to this moment."), false),
        new(L.T("واژه‌ها و اصطلاحات", "Words and phrases"), L.T("برای یادگیری زبان: ۸ تا ۱۰ واژه یا اصطلاح کاربردی از گفت‌وگوهای همین ویدیو (ترجیحاً چند دقیقهٔ اخیر) انتخاب کن؛ برای هر کدام: خود عبارت به زبان اصلی، معنی فارسی، و جمله‌ای که در ویدیو آمده با زمانش.", "For language learning: pick 8 to 10 useful words or phrases from this video's dialogue (preferably the last few minutes); for each: the phrase in the original language, its meaning, and the line from the video with its timestamp."), false),
        new(L.T("فصل‌بندی", "Chapters"), L.T("این ویدیو را به ۵ تا ۱۲ فصل معنادار تقسیم کن. هر فصل در یک خط و دقیقاً به این شکل: [زمان شروع] عنوان کوتاه فارسی. عنوان‌ها چیزی از داستان را لو ندهند. هیچ توضیح دیگری ننویس.", "Split this video into 5 to 12 meaningful chapters. One chapter per line, exactly in this form: [start time] short title. The titles must not give away the story. Write nothing else."), true, Chapters: true),
    };

    public AssistantWindow(MainWindow main)
    {
        InitializeComponent();
        _main = main;
        Owner = main;
        foreach (var q in Quick)
        {
            var b = new Button { Style = (Style)FindResource("PillButton"), Content = q.Label, Margin = new Thickness(0, 0, 6, 6) };
            b.Click += (_, _) => Ask(q.Label, q.Prompt, q.Whole, q.Chapters, q.Look);
            Chips.Children.Add(b);
        }
        Input.AcceptsReturn = true;
        Input.PreviewKeyDown += OnInputKey;
        _clock = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => UpdateContext(), Dispatcher);
        main.Vm.MediaStarted += OnMediaStarted;
        Loaded += (_, _) => { Place(); Input.Focus(); };
        IsVisibleChanged += (_, _) => { if (IsVisible) _clock.Start(); else _clock.Stop(); };
        Closed += (_, _) =>
        {
            main.Vm.MediaStarted -= OnMediaStarted;
            _clock.Stop();
            _cts?.Cancel();
        };
        Reset();
    }

    /// <summary>The "look at this scene" chip (also from the quick-search palette).</summary>
    public void LookAtScene() => Ask(Quick[0].Label, Quick[0].Prompt, false, false, true);

    /// <summary>Asks a question from outside (the quick-search palette).</summary>
    public void AskFree(string question)
    {
        if (string.IsNullOrWhiteSpace(question)) return;
        Ask(question.Trim(), question.Trim(), false, false);
    }

    // ------------------------------------------------------------------ placement

    /// <summary>Along the left side of the player, between its top bar and its controls.</summary>
    public void Place()
    {
        var hwnd = new WindowInteropHelper(_main).Handle;
        if (hwnd == IntPtr.Zero || !Win32.GetWindowRect(hwnd, out var r)) return;
        var mi = new Win32.MONITORINFO { cbSize = Marshal.SizeOf<Win32.MONITORINFO>() };
        if (Win32.GetMonitorInfo(Win32.MonitorFromWindow(hwnd, 2), ref mi))
        {
            // a maximized window reaches a few pixels past the screen
            r.Left = Math.Max(r.Left, mi.rcMonitor.Left);
            r.Top = Math.Max(r.Top, mi.rcMonitor.Top);
            r.Right = Math.Min(r.Right, mi.rcMonitor.Right);
            r.Bottom = Math.Min(r.Bottom, mi.rcMonitor.Bottom);
        }
        var dpi = VisualTreeHelper.GetDpi(_main);
        double left = r.Left / dpi.DpiScaleX, top = r.Top / dpi.DpiScaleY, bottom = r.Bottom / dpi.DpiScaleY;
        double room = bottom - top - 60 - 96;
        Height = Math.Clamp(room, 380, 760);
        Left = left + 6;
        Top = top + 60 + Math.Max(0, (room - Height) / 2);
    }

    // ------------------------------------------------------------------ conversation

    private void OnMediaStarted()
    {
        if (_main.Vm.Current != _item) Reset();
    }

    private void Reset()
    {
        SetAttach(false);
        _cts?.Cancel();
        _busy = false;
        SetBusy(false);
        _turns.Clear();
        Messages.Children.Clear();
        _item = _main.Vm.Current;
        NewChatButton.Visibility = Visibility.Collapsed;
        UpdateContext();
        Messages.Children.Add(Welcome());
        var chapters = Chips.Children.OfType<Button>().LastOrDefault();
        if (chapters != null) chapters.Visibility = _main.Vm.IsLive ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UpdateContext()
    {
        var vm = _main.Vm;
        ContextText.Text = vm.HasMedia
            ? (vm.IsLive ? L.T("زنده · ", "LIVE · ") : L.T("تا ", "Up to ") + Fa.Time(vm.Position, vm.Duration >= 3600) + " · ") + vm.Title
            : L.T("ویدیویی پخش نمی‌شود", "No video is playing");
    }

    private UIElement Welcome()
    {
        var panel = new StackPanel { Margin = new Thickness(0, 6, 0, 8) };
        panel.Children.Add(new TextBlock
        {
            Text = L.T("سلام! من گفت‌وگوهای همین ویدیو را تا همین لحظه خوانده‌ام — نه جلوتر، پس چیزی لو نمی‌رود — و تصویر همین لحظه را هم می‌توانم ببینم. بپرسید، یا یکی از دکمه‌های پایین را بزنید.", "Hi! I've read this video's dialogue up to this very moment — not beyond, so nothing gets spoiled — and I can see the current frame too. Ask away, or press one of the buttons below."),
            TextWrapping = TextWrapping.Wrap, LineHeight = 23, Foreground = (Brush)FindResource("Text"),
        });
        panel.Children.Add(new TextBlock
        {
            Text = L.T("زمان‌هایی که در پاسخ‌ها می‌آید قابل کلیک است و ویدیو را به همان لحظه می‌برد.", "Timestamps in the answers are clickable and take the video to that moment."),
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), FontSize = 12, Foreground = (Brush)FindResource("TextDim"),
        });
        if (string.IsNullOrWhiteSpace(SettingsService.Current.GeminiApiKey)) panel.Children.Add(KeyNote());
        return panel;
    }

    private UIElement KeyNote()
    {
        var g = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        var b = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 9, 12, 9), Background = new SolidColorBrush(Color.FromArgb(0x33, 0xFB, 0xBF, 0x24)), Child = g };
        g.Children.Add(new TextBlock { Text = L.T("دستیار با کلید رایگان Gemini کار می‌کند.", "The assistant works with a free Gemini key."), Foreground = new SolidColorBrush(Color.FromRgb(0xFD, 0xE6, 0x8A)), FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 110, 0), TextWrapping = TextWrapping.Wrap });
        var btn = new Button { Style = (Style)FindResource("PillButton"), Content = L.T("وارد کردن کلید", "Enter a key"), HorizontalAlignment = HorizontalAlignment.Right };
        btn.Click += (_, _) => { Close(); _main.ShowPage("settings"); };
        g.Children.Add(btn);
        return b;
    }

    private async void Ask(string shown, string prompt, bool whole, bool chapters, bool look = false)
    {
        if (_busy) return;
        var vm = _main.Vm;
        if (!vm.HasMedia) { AddNote(L.T("اول یک ویدیو یا شبکه را پخش کنید.", "Play a video or channel first.")); return; }
        if (string.IsNullOrWhiteSpace(SettingsService.Current.GeminiApiKey)) { Messages.Children.Add(KeyNote()); ScrollToEnd(); return; }
        look |= _attachFrame;
        SetAttach(false);
        _busy = true;
        SetBusy(true);
        // the picture is taken the moment the question is asked
        byte[]? frame = look ? await vm.CaptureFrameJpegAsync() : null;
        if (look && frame == null) AddNote(L.T("تصویری برای نشان دادن نیست (فایل صوتی است یا تصویر هنوز آماده نیست).", "There's no picture to show (it's an audio file or the picture isn't ready yet)."));
        AddUser(shown, frame);
        var answer = AddAnswer();
        bool userTurnAdded = false;
        try
        {
            var ctx = await vm.BuildAssistantContextAsync(whole);
            if (ctx == null) { ShowError(answer, L.T("ویدیویی پخش نمی‌شود.", "No video is playing.")); return; }
            if (ctx.Lines == 0 && frame == null) { ShowError(answer, NoTranscriptText(vm)); return; }
            Log.Info($"assistant: ask ({ctx.Lines} lines, {ctx.Transcript.Length} chars, whole={ctx.WholeVideo}, frame={(frame == null ? "-" : frame.Length / 1024 + " KB")}) {shown}");
            _turns.Add((true, prompt));
            userTurnAdded = true;
            var sb = new StringBuilder();
            bool finished = false;
            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            var text = await GeminiTranslator.ChatStreamAsync(SystemPrompt(ctx), _turns.ToList(), piece => Dispatcher.BeginInvoke(() =>
            {
                if (finished || ct.IsCancellationRequested) return;
                sb.Append(piece);
                answer.Text = sb.ToString();
                ScrollToEnd();
            }), ct, frame);
            finished = true;
            if (ct.IsCancellationRequested) return;
            _turns.Add((false, text));
            Render(answer, text);
            ShowChapters(text, asked: chapters);
            ScrollToEnd();
        }
        catch (GeminiException ex)
        {
            if (userTurnAdded && _turns.Count > 0 && _turns[^1].User) _turns.RemoveAt(_turns.Count - 1);
            ShowError(answer, ex.Message);
            Log.Info("assistant: " + ex.Message);
        }
        catch (OperationCanceledException)
        {
            // stopped (Esc), a new chat, or the window closed: the unanswered question is dropped
            if (userTurnAdded && _turns.Count > 0 && _turns[^1].User) _turns.RemoveAt(_turns.Count - 1);
        }
        catch (Exception ex)
        {
            if (userTurnAdded && _turns.Count > 0 && _turns[^1].User) _turns.RemoveAt(_turns.Count - 1);
            ShowError(answer, L.T("پاسخ دستیار نیامد: ", "The assistant didn't answer: ") + ex.Message);
            Log.Error("assistant failed", ex);
        }
        finally
        {
            _busy = false;
            SetBusy(false);
            NewChatButton.Visibility = Visibility.Visible;
        }
    }

    private static string NoTranscriptText(PlayerViewModel vm) => vm.IsLive
        ? L.T("از این پخش زنده هنوز گفت‌وگویی خوانده نشده. زیرنویس فارسی (C) را روشن کنید تا دستیار هم آنچه گفته می‌شود را بشنود.", "No dialogue has been read from this live stream yet. Turn on smart subtitles (C) so the assistant hears what's being said too.")
        : L.T("این ویدیو زیرنویس یا متن گفتار ندارد و دستیار از روی گفت‌وگوها می‌فهمد. یک فایل زیرنویس اضافه کنید یا «جستجوی زیرنویس» را بزنید.", "This video has no subtitles or transcript, and the assistant understands it through the dialogue. Add a subtitle file or press “Search subtitles”.");

    private static string SystemPrompt(AssistantContext c)
    {
        var sb = new StringBuilder();
        sb.Append("You are the AI assistant built into \"Nava\", a video player. The viewer is watching a video and asks you about it.\n");
        sb.Append("Video title: ").Append(c.Title).Append('\n');
        if (c.About.Length > 0) sb.Append(c.About).Append('\n');
        if (c.IsLive) sb.Append("This is a live broadcast.\n");
        sb.Append("The viewer is now at [").Append(PlayerViewModel.Stamp(c.Position)).Append("].\n");
        sb.Append(c.WholeVideo
            ? "Below is the transcript of the whole video (subtitle lines with their start times).\n"
            : "Below is the transcript (subtitle lines with their start times) from the start up to the viewer's current moment — nothing after it.\n");
        sb.Append("""

            Rules:
            - Always answer in fluent, natural {LANG}, in a warm conversational tone.
            - Ground your answers in the transcript. You may add general knowledge about the title, its people or its topic, but NEVER reveal or hint at anything that happens after the viewer's current moment (no spoilers), even if you know the story.
            - When you refer to a moment, cite its time in square brackets with Latin digits exactly as the transcript writes it, e.g. [12:05] or [1:02:05]; the viewer can click it to jump there.
            - Be concise and well organised: a short answer or a few bullet points. Use **bold** sparingly. No preamble and no closing questions.
            - Subtitles rarely name the speaker: infer who speaks carefully and say so when unsure.
            - If the transcript doesn't contain the answer, say so in one sentence and offer what you can.
            - When an image is attached, it is the frame on screen at the viewer's current moment: describe what is actually visible, name well-known people, places or works only when you recognise them with reasonable confidence, and translate any text in it into {LANG}.

            TRANSCRIPT:

            """.Replace("{LANG}", L.En ? "English" : "Persian (Farsi)"));
        sb.Append(c.Transcript);
        return sb.ToString();
    }

    // ------------------------------------------------------------------ bubbles

    private void AddUser(string text, byte[]? frame = null)
    {
        if (frame != null)
        {
            // the picture Gemini was shown, small, above the question
            var bmp = new System.Windows.Media.Imaging.BitmapImage();
            bmp.BeginInit();
            bmp.StreamSource = new System.IO.MemoryStream(frame);
            bmp.DecodePixelWidth = 440;
            bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            bmp.EndInit();
            bmp.Freeze();
            var pic = new Border
            {
                Width = 220, CornerRadius = new CornerRadius(12), Margin = new Thickness(48, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Right,
                Height = 220 * bmp.PixelHeight / Math.Max(1.0, bmp.PixelWidth), FlowDirection = FlowDirection.LeftToRight,
                Background = new ImageBrush(bmp) { Stretch = Stretch.UniformToFill },
            };
            Messages.Children.Add(pic);
        }
        var b = new Border
        {
            Background = (Brush)FindResource("AccentGradient"),
            CornerRadius = new CornerRadius(16, 16, 16, 4),
            Padding = new Thickness(14, 9, 14, 10),
            Margin = new Thickness(48, 10, 0, 4),
            HorizontalAlignment = HorizontalAlignment.Right,
            Child = new TextBlock { Text = text, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, LineHeight = 22 },
        };
        Controls.Bidi.SetAuto(b.Child, "Right");
        Messages.Children.Add(b);
        ScrollToEnd();
    }

    private TextBlock AddAnswer()
    {
        var tb = new TextBlock
        {
            Text = L.T("✦ در حال خواندن گفت‌وگوها و فکر کردن…", "✦ Reading the dialogue and thinking…"),
            Foreground = (Brush)FindResource("TextDim"),
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 24,
            FontSize = 13.5,
        };
        var copy = new MenuItem { Header = L.T("کپی پاسخ", "Copy answer") };
        copy.Click += (_, _) => { try { Clipboard.SetText(new TextRange(tb.ContentStart, tb.ContentEnd).Text); } catch { /* clipboard busy */ } };
        tb.ContextMenu = new ContextMenu { Items = { copy } };
        var b = new Border
        {
            Background = (Brush)FindResource("Bg2"),
            BorderBrush = (Brush)FindResource("Stroke"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16, 16, 4, 16),
            Padding = new Thickness(14, 10, 14, 12),
            Margin = new Thickness(0, 4, 18, 4),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Child = tb,
        };
        Messages.Children.Add(b);
        ScrollToEnd();
        return tb;
    }

    private void ShowError(TextBlock tb, string message)
    {
        tb.Inlines.Clear();
        tb.Inlines.Add(new Run(message) { Foreground = (Brush)FindResource("Warning") });
    }

    private void AddNote(string text)
    {
        Messages.Children.Add(new TextBlock { Text = text, Foreground = (Brush)FindResource("TextDim"), FontSize = 12.5, Margin = new Thickness(0, 8, 0, 4), TextWrapping = TextWrapping.Wrap });
        ScrollToEnd();
    }

    private void ScrollToEnd() => Scroll.ScrollToEnd();

    private void SetBusy(bool busy)
    {
        SendButton.IsEnabled = !busy;
        SendButton.Opacity = busy ? 0.45 : 1;
        foreach (var b in Chips.Children.OfType<Button>()) b.IsEnabled = !busy;
    }

    // ------------------------------------------------------------------ light markdown, time links

    private static readonly Regex Heading = new(@"^\s*#{1,4}\s+(.*)$", RegexOptions.Compiled);
    private static readonly Regex Bullet = new(@"^\s*[-*•]\s+(.*)$", RegexOptions.Compiled);
    private static readonly Regex Inline = new(@"\*\*(?<b>[^*]+)\*\*|\[?(?<t>\d{1,2}:\d{2}(?::\d{2})?)\]?", RegexOptions.Compiled);

    private void Render(TextBlock tb, string md)
    {
        tb.Inlines.Clear();
        tb.Foreground = (Brush)FindResource("Text");
        var lines = md.Replace("\r", "").Trim().Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            if (i > 0) tb.Inlines.Add(new LineBreak());
            var line = lines[i].TrimEnd();
            if (line.Length == 0) continue;
            bool bold = false;
            if (Heading.Match(line) is { Success: true } h) { line = h.Groups[1].Value; bold = true; }
            if (Bullet.Match(line) is { Success: true } b)
            {
                tb.Inlines.Add(new Run("•  ") { Foreground = (Brush)FindResource("Accent2"), FontWeight = FontWeights.Bold });
                line = b.Groups[1].Value;
            }
            AddInlines(tb.Inlines, line, bold);
        }
    }

    private void AddInlines(InlineCollection inlines, string text, bool bold)
    {
        int at = 0;
        foreach (Match m in Inline.Matches(text))
        {
            if (m.Index > at) inlines.Add(Plain(text[at..m.Index], bold));
            if (m.Groups["b"].Success) inlines.Add(Plain(m.Groups["b"].Value, true));
            else inlines.Add(TimeLink(m.Groups["t"].Value));
            at = m.Index + m.Length;
        }
        if (at < text.Length) inlines.Add(Plain(text[at..], bold));
    }

    private static Run Plain(string s, bool bold) =>
        new(s.Replace("*", "")) { FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal };

    private Inline TimeLink(string stamp)
    {
        double t = ParseStamp(stamp);
        var link = new Hyperlink(new Run("⏵" + Fa.Digits(Latin(stamp))))
        {
            Foreground = (Brush)FindResource("Accent2"),
            TextDecorations = null,
            Cursor = Cursors.Hand,
            ToolTip = L.T("رفتن به این لحظه", "Go to this moment"),
            FontWeight = FontWeights.SemiBold,
        };
        link.Click += (_, _) => _main.Vm.SeekToCited(t);
        return link;
    }

    private static string Latin(string s) => new(s.Select(ch => char.IsDigit(ch) ? (char)('0' + (int)char.GetNumericValue(ch)) : ch).ToArray());

    private static double ParseStamp(string stamp)
    {
        double t = 0;
        foreach (var part in Latin(stamp).Split(':')) t = t * 60 + double.Parse(part, CultureInfo.InvariantCulture);
        return t;
    }

    /// <summary>
    /// "[12:05] title" lines of a chapters answer go on the seek bar too (when the video has none of its own) —
    /// asked with the chip, or in the viewer's own words when the answer is a list of times and titles.
    /// </summary>
    private void ShowChapters(string text, bool asked)
    {
        var list = new List<(double, string)>();
        int lines = 0;
        foreach (var raw in text.Split('\n'))
        {
            if (raw.Trim().Length == 0) continue;
            lines++;
            var m = Regex.Match(raw, @"^\s*(?:[-*•]|\d+[.)])?\s*\**\[?(?<t>\d{1,2}:\d{2}(?::\d{2})?)\]?\**\s*[-–—:]?\s*(?<title>.+?)\s*$");
            if (!m.Success) continue;
            var title = m.Groups["title"].Value.Replace("*", "").Trim();
            if (title.Length > 0) list.Add((ParseStamp(m.Groups["t"].Value), title.Length > 60 ? title[..60] + "…" : title));
        }
        bool looksLikeChapters = list.Count >= 3 && list.Count >= lines * 0.7;
        if ((asked ? list.Count >= 2 : looksLikeChapters) && _main.Vm.SetAiChapters(list)) AddNote(L.T("✓ فصل‌ها روی نوار زمان هم نشانه‌گذاری شد.", "✓ The chapters were also marked on the timeline."));
    }

    // ------------------------------------------------------------------ input

    private void OnInputKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            e.Handled = true;
            Send();
        }
    }

    private void OnSend(object sender, RoutedEventArgs e) => Send();

    private void OnAttach(object sender, RoutedEventArgs e) => SetAttach(!_attachFrame);

    private void SetAttach(bool on)
    {
        _attachFrame = on;
        AttachBack.Background = on ? (Brush)FindResource("AccentGradient") : (Brush)FindResource("Bg3");
        AttachGlyph.Foreground = on ? Brushes.White : (Brush)FindResource("TextDim");
        Input.Tag = on ? L.T("دربارهٔ تصویر همین لحظه بپرسید…", "Ask about the current frame…") : L.T("هر چیزی دربارهٔ همین ویدیو بپرسید…", "Ask anything about this video…");
    }

    private void Send()
    {
        var q = Input.Text.Trim();
        if (q.Length == 0 || _busy) return;
        Input.Clear();
        Ask(q, q, false, false);
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        if (_busy) { _cts?.Cancel(); return; }
        Close();
    }

    private void OnNewChat(object sender, RoutedEventArgs e) => Reset();
    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void OnDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) try { DragMove(); } catch { /* released */ }
    }

    /// <summary>Test hook: the conversation as text.</summary>
    public string TestDump() => string.Join("\n---\n", Messages.Children.OfType<FrameworkElement>().Select(e => e switch
    {
        Border { Child: TextBlock t } => new TextRange(t.ContentStart, t.ContentEnd).Text,
        TextBlock t => t.Text,
        _ => e.GetType().Name,
    }));
}
