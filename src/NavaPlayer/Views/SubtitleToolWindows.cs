using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using NavaPlayer.Playback;
using NavaPlayer.Services;
using NavaPlayer.Subtitles;
using NavaPlayer.Translation;

namespace NavaPlayer.Views;

/// <summary>Shared look for the small code-built subtitle windows (theme brushes, right-to-left).</summary>
internal static class ToolWindow
{
    public static void Theme(Window w, Window owner, string title, double width, double height)
    {
        w.Owner = owner; w.Title = title; w.Width = width; w.Height = height;
        w.MinWidth = Math.Min(width, 380); w.MinHeight = Math.Min(height, 240);
        w.WindowStartupLocation = WindowStartupLocation.CenterOwner; w.FlowDirection = L.Flow;
        w.SetResourceReference(Control.BackgroundProperty, "Bg1"); w.SetResourceReference(Control.ForegroundProperty, "Text"); w.SetResourceReference(Control.FontFamilyProperty, "UiFont");
        w.ShowInTaskbar = false;
    }

    public static Button Button(string text, Action run, bool primary = false)
    {
        var b = new Button { Content = text, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(14, 7, 14, 7) };
        b.SetResourceReference(FrameworkElement.StyleProperty, primary ? "PrimaryButton" : "SecondaryButton");
        b.Click += (_, _) => run();
        return b;
    }

    /// <summary>A thin progress line, hidden until something runs.</summary>
    public static ProgressBar Bar(Thickness margin)
    {
        var bar = new ProgressBar { Height = 6, Maximum = 1, BorderThickness = default, Margin = margin, Visibility = Visibility.Collapsed };
        bar.SetResourceReference(Control.ForegroundProperty, "Accent");
        bar.SetResourceReference(Control.BackgroundProperty, "GlassHover");
        return bar;
    }

    public static TextBlock Dim(string text) { var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }; t.SetResourceReference(TextBlock.ForegroundProperty, "TextDim"); return t; }

    public static string Clock(double t) => Fa.Digits(TimeSpan.FromSeconds(Math.Max(0, t)).ToString(t >= 3600 ? @"h\:mm\:ss" : @"m\:ss", CultureInfo.InvariantCulture));
}

/// <summary>Right-click → "correct this line": the viewer's Persian replaces the translation and is learned.</summary>
public sealed class CorrectionWindow : Window
{
    public CorrectionWindow(MainWindow owner, TranslationUnit unit)
    {
        ToolWindow.Theme(this, owner, L.T("اصلاح ترجمهٔ این خط", "Correct this line's translation"), 620, 380);
        var root = new DockPanel { Margin = new Thickness(20) }; Content = root;
        var top = new StackPanel(); DockPanel.SetDock(top, Dock.Top); root.Children.Add(top);
        top.Children.Add(ToolWindow.Dim(L.T("متن اصلی:", "Original text:")));
        top.Children.Add(new TextBlock { Text = unit.Source, TextWrapping = TextWrapping.Wrap, FlowDirection = MainWindow.StartsRtl(unit.Source) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight, FontSize = 15, Margin = new Thickness(0, 4, 0, 12) });
        top.Children.Add(ToolWindow.Dim(L.T("ترجمهٔ درست (همین خط و خط‌های یکسان عوض می‌شوند؛ ترجمه‌های بعدی و قسمت‌های بعدی سریال از آن پیروی می‌کنند):", "Correct translation (this line and identical lines change; later translations and later episodes of the series follow it):")));
        var box = new TextBox { Text = unit.Fa ?? "", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, FontSize = 17, MinHeight = 90, Margin = new Thickness(0, 6, 0, 0), FlowDirection = TargetLanguage.Flow, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) }; DockPanel.SetDock(buttons, Dock.Bottom); root.Children.Add(buttons);
        void Save()
        {
            if (box.Text.Trim().Length == 0) return;
            owner.Vm.CorrectPersianLine(unit, box.Text);
            Close();
        }
        buttons.Children.Add(ToolWindow.Button(L.T("ذخیره و یادگیری", "Save and learn"), Save, primary: true));
        buttons.Children.Add(ToolWindow.Button(L.T("انصراف", "Cancel"), Close));
        root.Children.Add(box);
        box.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None) { e.Handled = true; Save(); } };
        Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }
}

/// <summary>Searches the film's dialogue (original and Persian); a click jumps to the line.</summary>
public sealed class DialogueSearchWindow : Window
{
    private readonly PlayerViewModel _vm;
    private readonly TextBox _query = new() { FontSize = 15, Padding = new Thickness(8, 6, 8, 6) };
    private readonly ListBox _list = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, BorderThickness = new Thickness(0) };
    private readonly TextBlock _status = ToolWindow.Dim("");
    private List<PlayerViewModel.DialogueLine> _lines = new();

    public DialogueSearchWindow(MainWindow owner)
    {
        _vm = owner.Vm;
        ToolWindow.Theme(this, owner, L.T("جستجو در دیالوگ‌ها", "Search the dialogue"), 640, 620);
        ShowInTaskbar = true;
        var root = new DockPanel { Margin = new Thickness(18) }; Content = root;
        var top = new StackPanel(); DockPanel.SetDock(top, Dock.Top); root.Children.Add(top);
        top.Children.Add(ToolWindow.Dim(L.T("یک کلمه یا جمله (ترجمه یا زبان اصلی) بنویسید؛ با کلیک روی هر خط فیلم به همان صحنه می‌رود.", "Type a word or a sentence (translated or in the original language); click any line to jump to that scene.")));
        _query.Margin = new Thickness(0, 8, 0, 6);
        top.Children.Add(_query);
        top.Children.Add(_status);
        _list.SetResourceReference(StyleProperty, "PlainListBox"); _list.SetResourceReference(ItemsControl.ItemContainerStyleProperty, "TextListItem");
        _list.Margin = new Thickness(0, 8, 0, 0);
        ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
        root.Children.Add(_list);
        _query.TextChanged += (_, _) => Filter();
        _list.MouseLeftButtonUp += (_, _) => Jump();
        _list.KeyDown += (_, e) => { if (e.Key == Key.Enter) Jump(); };
        _query.KeyDown += (_, e) => { if (e.Key == Key.Down && _list.Items.Count > 0) { _list.SelectedIndex = 0; ((ListBoxItem?)_list.ItemContainerGenerator.ContainerFromIndex(0))?.Focus(); } else if (e.Key == Key.Enter) { _list.SelectedIndex = 0; Jump(); } };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Loaded += async (_, _) =>
        {
            _query.Focus();
            _status.Text = L.T("خواندن دیالوگ‌ها…", "Reading the dialogue…");
            try { _lines = await _vm.DialogueLinesAsync(); }
            catch (Exception ex) { _status.Text = ex.Message; return; }
            if (_lines.Count == 0) { _status.Text = L.T("این ویدیو زیرنویس متنی برای جستجو ندارد (زیرنویس هوشمند را روشن کنید یا یک زیرنویس انتخاب کنید).", "This video has no text subtitles to search (turn on smart subtitles or choose a subtitle track)."); return; }
            Filter();
        };
    }

    private static string Fold(string s) =>
        s.Replace('ي', 'ی').Replace('ك', 'ک').Replace("‌", " ").Replace('\n', ' ').ToLowerInvariant();

    private void Filter()
    {
        var q = Fold(_query.Text.Trim());
        var hits = q.Length == 0 ? _lines : _lines.Where(l => Fold(l.Source).Contains(q) || (l.Fa != null && Fold(l.Fa).Contains(q))).ToList();
        _list.Items.Clear();
        foreach (var l in hits.Take(400))
        {
            var row = new Grid { Margin = new Thickness(2, 6, 2, 6), Tag = l };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var time = new TextBlock { Text = ToolWindow.Clock(l.Start), FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Top };
            time.SetResourceReference(TextBlock.ForegroundProperty, "Accent2");
            row.Children.Add(time);
            var texts = new StackPanel(); Grid.SetColumn(texts, 1); row.Children.Add(texts);
            if (l.Fa != null) { var tr = new TextBlock { Text = l.Fa, TextWrapping = TextWrapping.Wrap, FontSize = 14 }; Controls.Bidi.SetAuto(tr, "Right"); texts.Children.Add(tr); }
            var src = ToolWindow.Dim(l.Source.Replace('\n', ' ')); Controls.Bidi.SetAuto(src, "Right"); src.FontSize = 12.5;
            texts.Children.Add(src);
            _list.Items.Add(new ListBoxItem { Content = row, Tag = l, Cursor = Cursors.Hand });
        }
        _status.Text = q.Length == 0
            ? Fa.Num(_lines.Count) + L.T(" خط دیالوگ", " dialogue lines")
            : hits.Count == 0 ? L.T("چیزی پیدا نشد", "Nothing found") : Fa.Num(hits.Count) + L.T(" خط پیدا شد", " lines found") + (hits.Count > 400 ? L.T(" (۴۰۰ خط اول)", " (first 400 lines)") : "");
    }

    private void Jump()
    {
        if (_list.SelectedItem is ListBoxItem { Tag: PlayerViewModel.DialogueLine l })
        {
            _vm.Seek(Math.Max(0, l.Start - 0.4));
            if (_vm.IsPaused) _vm.PlayPause();
        }
    }
}

/// <summary>Learning mode: a word's meaning in its sentence, how it sounds, and a button to keep it.</summary>
public sealed class WordWindow : Window
{
    private readonly CancellationTokenSource _cts = new();

    public WordWindow(MainWindow owner, string word, string sentence, Point screen)
    {
        ToolWindow.Theme(this, owner, L.T("معنی کلمه", "Word meaning"), 380, 300);
        WindowStyle = WindowStyle.ToolWindow; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        var area = SystemParameters.WorkArea;
        Left = Math.Clamp(screen.X - 190, area.Left, area.Right - 390);
        Top = Math.Clamp(screen.Y - 330, area.Top, area.Bottom - 340);
        var vm = owner.Vm;
        var panel = new StackPanel { Margin = new Thickness(18, 14, 18, 16) }; Content = panel;
        var head = new StackPanel { Orientation = Orientation.Horizontal, FlowDirection = FlowDirection.LeftToRight };
        var title = new TextBlock { Text = word, FontSize = 22, FontWeight = FontWeights.Bold };
        var ipa = ToolWindow.Dim(""); ipa.FontSize = 15; ipa.Margin = new Thickness(10, 6, 0, 0); ipa.TextWrapping = TextWrapping.NoWrap;
        head.Children.Add(title); head.Children.Add(ipa);
        panel.Children.Add(head);
        var pos = ToolWindow.Dim(""); pos.Margin = new Thickness(0, 2, 0, 6);
        panel.Children.Add(pos);
        var meaning = new TextBlock { Text = L.T("در حال یافتن معنی…", "Looking up the meaning…"), FontSize = 18, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        meaning.SetResourceReference(TextBlock.ForegroundProperty, "Accent2");
        panel.Children.Add(meaning);
        var note = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        panel.Children.Add(note);
        var example = ToolWindow.Dim(""); example.FlowDirection = FlowDirection.LeftToRight; example.FontStyle = FontStyles.Italic; example.Margin = new Thickness(0, 6, 0, 0);
        panel.Children.Add(example);
        var buttons = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
        panel.Children.Add(buttons);
        PlayerViewModel.WordInfo? info = null;
        var save = ToolWindow.Button(L.T("ذخیره در فهرست واژه‌ها", "Save to the word list"), () =>
        {
            if (info == null) return;
            bool added = vm.SaveWord(info, sentence);
            vm.ShowMessage("", added ? L.T($"«{info.Word}» به فهرست واژه‌ها اضافه شد", $"“{info.Word}” added to the word list") : L.T($"«{info.Word}» از قبل در فهرست هست", $"“{info.Word}” is already in the list"));
            Close();
        }, primary: true);
        save.IsEnabled = false;
        buttons.Children.Add(save);
        buttons.Children.Add(ToolWindow.Button(L.T("تلفظ 🔊", "Pronounce 🔊"), () => _ = vm.SpeakWordAsync(info?.Word ?? word, _cts.Token)));
        buttons.Children.Add(ToolWindow.Button(L.T("فهرست واژه‌ها", "Word list"), () => { new VocabularyWindow(owner).Show(); Close(); }));
        Closed += (_, _) => _cts.Cancel();
        Deactivated += (_, _) => { if (IsLoaded && !_closing) { _closing = true; Close(); } };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Loaded += async (_, _) =>
        {
            _ = vm.SpeakWordAsync(word, _cts.Token);
            try
            {
                info = await vm.LookupWordAsync(word, sentence, _cts.Token);
                if (info == null) { meaning.Text = L.T("معنی پیدا نشد", "Meaning not found"); return; }
                title.Text = info.Word;
                ipa.Text = info.Ipa;
                pos.Text = info.Pos;
                meaning.Text = info.Fa;
                note.Text = info.Note;
                example.Text = info.Example;
                save.IsEnabled = true;
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                meaning.Text = GeminiTranslator.HasTextEngine ? L.T("معنی پیدا نشد: ", "Meaning not found: ") + ex.Message : L.T("برای دیدن معنی، کلید رایگان Gemini را در تنظیمات وارد کنید", "To see meanings, enter a free Gemini key in Settings");
            }
        };
    }

    private bool _closing;
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e) { _closing = true; base.OnClosing(e); }
}

/// <summary>The saved words, with their sentence and meaning; exported as CSV (for Anki or a spreadsheet).</summary>
public sealed class VocabularyWindow : Window
{
    public VocabularyWindow(MainWindow owner)
    {
        ToolWindow.Theme(this, owner, L.T("فهرست واژه‌های من", "My word list"), 760, 560);
        ShowInTaskbar = true;
        var vm = owner.Vm;
        var root = new DockPanel { Margin = new Thickness(18) }; Content = root;
        var list = PlayerViewModel.LoadVocabulary();
        var grid = new DataGrid
        {
            AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false, HeadersVisibility = DataGridHeadersVisibility.Column,
            GridLinesVisibility = DataGridGridLinesVisibility.Horizontal, ItemsSource = list.OrderByDescending(v => v.Added).ToList(),
        };
        grid.SetResourceReference(BackgroundProperty, "Bg2"); grid.SetResourceReference(ForegroundProperty, "Text"); grid.SetResourceReference(DataGrid.RowBackgroundProperty, "Bg2");
        var header = new Style(typeof(System.Windows.Controls.Primitives.DataGridColumnHeader));
        header.Setters.Add(new Setter(BackgroundProperty, FindResource("Bg3"))); header.Setters.Add(new Setter(ForegroundProperty, FindResource("Text"))); header.Setters.Add(new Setter(PaddingProperty, new Thickness(8)));
        grid.Resources[typeof(System.Windows.Controls.Primitives.DataGridColumnHeader)] = header;
        var wrap = new Style(typeof(TextBlock)); wrap.Setters.Add(new Setter(TextBlock.TextWrappingProperty, TextWrapping.Wrap));
        grid.Columns.Add(new DataGridTextColumn { Header = L.T("واژه", "Word"), Binding = new System.Windows.Data.Binding("Word"), Width = 120 });
        grid.Columns.Add(new DataGridTextColumn { Header = L.T("تلفظ", "Pronunciation"), Binding = new System.Windows.Data.Binding("Ipa"), Width = 110 });
        grid.Columns.Add(new DataGridTextColumn { Header = L.T("معنی", "Meaning"), Binding = new System.Windows.Data.Binding("Fa"), Width = 150, ElementStyle = wrap });
        grid.Columns.Add(new DataGridTextColumn { Header = L.T("جمله", "Sentence"), Binding = new System.Windows.Data.Binding("Sentence"), Width = new DataGridLength(1, DataGridLengthUnitType.Star), ElementStyle = wrap });
        grid.Columns.Add(new DataGridTextColumn { Header = L.T("از", "From"), Binding = new System.Windows.Data.Binding("Source"), Width = 120, ElementStyle = wrap });
        var bottom = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) }; DockPanel.SetDock(bottom, Dock.Bottom); root.Children.Add(bottom);
        var status = ToolWindow.Dim(Fa.Num(list.Count) + L.T(" واژه", " words")); status.VerticalAlignment = VerticalAlignment.Center; status.Margin = new Thickness(12, 0, 0, 0);
        bottom.Children.Add(ToolWindow.Button(L.T("تلفظ", "Pronounce"), () => { if (grid.SelectedItem is PlayerViewModel.VocabEntry v) _ = vm.SpeakWordAsync(v.Word, CancellationToken.None); }));
        bottom.Children.Add(ToolWindow.Button(L.T("حذف", "Delete"), () =>
        {
            if (grid.SelectedItem is not PlayerViewModel.VocabEntry v) return;
            list.Remove(v);
            PlayerViewModel.SaveVocabulary(list);
            grid.ItemsSource = list.OrderByDescending(x => x.Added).ToList();
            status.Text = Fa.Num(list.Count) + L.T(" واژه", " words");
        }));
        bottom.Children.Add(ToolWindow.Button(L.T("خروجی CSV (Anki/اکسل)…", "Export CSV (Anki/Excel)…"), () =>
        {
            var dlg = new SaveFileDialog { Filter = "CSV|*.csv", FileName = "nava-vocabulary.csv" };
            if (dlg.ShowDialog(this) != true) return;
            static string Q(string s) => "\"" + (s ?? "").Replace("\"", "\"\"") + "\"";
            var sb = new StringBuilder("word,ipa,meaning,note,sentence,source\n");
            foreach (var v in list) sb.Append(string.Join(",", Q(v.Word), Q(v.Ipa), Q(v.Fa), Q(v.Note), Q(v.Sentence), Q(v.Source))).Append('\n');
            File.WriteAllText(dlg.FileName, sb.ToString(), new UTF8Encoding(true));
            status.Text = L.T("ذخیره شد: ", "Saved: ") + Fa.Ltr(Path.GetFileName(dlg.FileName));
        }));
        bottom.Children.Add(status);
        if (list.Count == 0)
        {
            var hint = ToolWindow.Dim(L.T("هنوز واژه‌ای ذخیره نشده است. «حالت یادگیری زبان» را روشن کنید و روی کلمه‌های زیرنویس انگلیسی کلیک کنید.", "No words saved yet. Turn on “Language-learning mode” and click words in English subtitles."));
            hint.Margin = new Thickness(0, 0, 0, 10);
            DockPanel.SetDock(hint, Dock.Top);
            root.Children.Add(hint);
        }
        root.Children.Add(grid);
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }
}

/// <summary>Progress of a video being written with its subtitles burned in.</summary>
public sealed class BurnWindow : Window
{
    private readonly CancellationTokenSource _cts = new();

    public BurnWindow(MainWindow owner, (string Video, string? Audio, IReadOnlyDictionary<string, string>? Headers) src, string assText, string output)
    {
        ToolWindow.Theme(this, owner, L.T("ساخت ویدیو با زیرنویس", "Make a video with subtitles"), 520, 230);
        ResizeMode = ResizeMode.NoResize; SizeToContent = SizeToContent.Height;
        var vm = owner.Vm;
        var panel = new StackPanel { Margin = new Thickness(22) }; Content = panel;
        var label = new TextBlock { Text = L.T("زیرنویس روی تصویر نوشته می‌شود — ", "The subtitles are burned into the picture — ") + Fa.Ltr(Path.GetFileName(output)), TextWrapping = TextWrapping.Wrap };
        panel.Children.Add(label);
        var bar = new ProgressBar { Height = 8, Margin = new Thickness(0, 12, 0, 8), Maximum = 1 };
        bar.SetResourceReference(ForegroundProperty, "Accent");
        panel.Children.Add(bar);
        var status = ToolWindow.Dim(L.T("آماده‌سازی…", "Preparing…"));
        panel.Children.Add(status);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
        panel.Children.Add(buttons);
        var cancel = ToolWindow.Button(L.T("لغو", "Cancel"), () => { _cts.Cancel(); });
        buttons.Children.Add(cancel);
        double duration = vm.Duration;
        long audio = vm.BurnAudioTrack() ?? 0;
        var sub = Path.Combine(Path.GetTempPath(), "nava-burn-" + Guid.NewGuid().ToString("N")[..8] + ".ass");
        long started = Environment.TickCount64;
        var progress = new Progress<double>(p =>
        {
            bar.Value = p;
            double secs = (Environment.TickCount64 - started) / 1000.0;
            string left = p > 0.02 ? L.T("، حدود ", " · about ") + Fa.Num(Math.Ceiling(secs / p * (1 - p) / 60)) + L.T(" دقیقه مانده", " min left") : "";
            status.Text = Fa.Percent(p) + left;
        });
        Closing += (_, e) => { if (!_done) { _cts.Cancel(); } };
        Loaded += async (_, _) =>
        {
            try
            {
                await File.WriteAllTextAsync(sub, assText, new UTF8Encoding(true));
                var encoder = await VideoBurner.BurnAsync(src.Video, src.Audio, sub, output, audio > 0 ? audio : null, duration, src.Headers, progress, _cts.Token);
                bar.Value = 1;
                status.Text = L.T($"ذخیره شد ✓ (رمزگذار: {encoder})", $"Saved ✓ (encoder: {encoder})");
                cancel.Content = L.T("بستن", "Close");
                _done = true;
                buttons.Children.Add(ToolWindow.Button(L.T("نمایش در پوشه", "Show in folder"), () =>
                {
                    try { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + output + "\""); } catch { }
                }, primary: true));
                cancel.Click += (_, _) => Close();
            }
            catch (OperationCanceledException) { status.Text = L.T("لغو شد", "Canceled"); _done = true; Close(); }
            catch (Exception ex) { status.Text = L.T("ساخت ویدیو ممکن نشد: ", "The video couldn't be made: ") + ex.Message; _done = true; cancel.Content = L.T("بستن", "Close"); cancel.Click += (_, _) => Close(); }
            finally { try { File.Delete(sub); } catch { } }
        };
    }

    private bool _done;
}
