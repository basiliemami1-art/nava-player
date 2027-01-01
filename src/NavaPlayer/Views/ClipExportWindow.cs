using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using NavaPlayer.Playback;
using NavaPlayer.Services;

namespace NavaPlayer.Views;

/// <summary>Saves a part of the film: a video (with translated or bilingual subtitles), only its sound, or an animated GIF. Ctrl+Shift+S.</summary>
public sealed class ClipExportWindow : Window
{
    private readonly MainWindow _owner;
    private readonly PlayerViewModel _vm;
    private CancellationTokenSource? _cts; // of the export that runs; the next one gets its own
    private bool _running;

    public ClipExportWindow(MainWindow owner)
    {
        _owner = owner;
        _vm = owner.Vm;
        ToolWindow.Theme(this, owner, L.T("ذخیرهٔ بخشی از فیلم", "Save a clip"), 560, 440);
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;

        var (initStart, initEnd) = _vm.CurrentClipRange();
        var panel = new StackPanel { Margin = new Thickness(22, 18, 22, 20) };
        Content = panel;

        panel.Children.Add(ToolWindow.Dim(L.T("از کجا تا کجا؟ زمان را بنویسید (مثلاً ۱:۲۵) یا هنگام پخش «همین لحظه» را بزنید. اگر تکرار A-B روشن باشد، همان بازه اینجاست.", "From where to where? Type the times (such as 1:25) or press “Now” while it plays. With an A-B repeat set, its range is already here.")));

        var rangeGrid = new Grid { Margin = new Thickness(0, 8, 0, 14) };
        rangeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        rangeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
        rangeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var startBox = new TextBox { Text = FormatClock(initStart), MinHeight = 36, Padding = new Thickness(10, 6, 10, 6), FlowDirection = FlowDirection.LeftToRight };
        var endBox = new TextBox { Text = FormatClock(initEnd), MinHeight = 36, Padding = new Thickness(10, 6, 10, 6), FlowDirection = FlowDirection.LeftToRight };

        var startPanel = new StackPanel();
        startPanel.Children.Add(new TextBlock { Text = L.T("شروع", "Start"), FontSize = 12, Margin = new Thickness(0, 0, 0, 4) });
        var startRow = new DockPanel();
        var setABtn = ToolWindow.Button(L.T("همین لحظه", "Now"), () => startBox.Text = FormatClock(_vm.Position));
        setABtn.Margin = new Thickness(6, 0, 0, 0);
        setABtn.Padding = new Thickness(10, 5, 10, 5);
        DockPanel.SetDock(setABtn, Dock.Right);
        startRow.Children.Add(setABtn);
        startRow.Children.Add(startBox);
        startPanel.Children.Add(startRow);

        var endPanel = new StackPanel();
        endPanel.Children.Add(new TextBlock { Text = L.T("پایان", "End"), FontSize = 12, Margin = new Thickness(0, 0, 0, 4) });
        var endRow = new DockPanel();
        var setBBtn = ToolWindow.Button(L.T("همین لحظه", "Now"), () => endBox.Text = FormatClock(_vm.Position));
        setBBtn.Margin = new Thickness(6, 0, 0, 0);
        setBBtn.Padding = new Thickness(10, 5, 10, 5);
        DockPanel.SetDock(setBBtn, Dock.Right);
        endRow.Children.Add(setBBtn);
        endRow.Children.Add(endBox);
        endPanel.Children.Add(endRow);

        Grid.SetColumn(startPanel, 0);
        Grid.SetColumn(endPanel, 2);
        rangeGrid.Children.Add(startPanel);
        rangeGrid.Children.Add(endPanel);
        panel.Children.Add(rangeGrid);

        // Format selector
        panel.Children.Add(new TextBlock { Text = L.T("ذخیره به شکل:", "Save as:"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
        var formatCombo = new ComboBox { MinHeight = 36, Margin = new Thickness(0, 0, 0, 12) };
        bool audioOnly = _vm.IsAudioOnly;
        if (!audioOnly)
            formatCombo.Items.Add(new ComboBoxItem { Content = L.T("ویدیو (MP4)", "Video (MP4)"), Tag = ClipKind.VideoMp4 });
        formatCombo.Items.Add(new ComboBoxItem { Content = L.T("فقط صدا (M4A)", "Sound only (M4A)"), Tag = ClipKind.AudioM4a });
        formatCombo.Items.Add(new ComboBoxItem { Content = L.T("فقط صدا (MP3)", "Sound only (MP3)"), Tag = ClipKind.AudioMp3 });
        formatCombo.Items.Add(new ComboBoxItem { Content = L.T("فقط صدا، بدون افت کیفیت (WAV)", "Sound only, lossless (WAV)"), Tag = ClipKind.AudioWav });
        if (!audioOnly)
            formatCombo.Items.Add(new ComboBoxItem { Content = L.T("تصویر متحرک (GIF)", "Animated picture (GIF)"), Tag = ClipKind.AnimatedGif });
        formatCombo.SelectedIndex = 0;
        panel.Children.Add(formatCombo);

        // Subtitles selector (for Video / GIF)
        var subSection = new StackPanel { Margin = new Thickness(0, 0, 0, 12), Visibility = audioOnly ? Visibility.Collapsed : Visibility.Visible };
        subSection.Children.Add(new TextBlock { Text = L.T("زیرنویس روی تصویر:", "Subtitles on the picture:"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
        var subCombo = new ComboBox { MinHeight = 36 };
        // only what this film really has: a translation once some lines are translated, its own track once one is chosen
        string wanted = "none";
        void Subtitles(string tag, string label, bool preferred)
        {
            subCombo.Items.Add(new ComboBoxItem { Content = label, Tag = tag });
            if (preferred) wanted = tag;
        }
        Subtitles("none", L.T("بدون زیرنویس", "None"), true);
        if (_vm.SubtitleTracks.Any(t => t.IsSelected)) Subtitles("active", L.T("زیرنویس انتخاب‌شدهٔ ویدیو", "The subtitle track in use"), true);
        if (_vm.HasTranslatedLines)
        {
            Subtitles("persian", L.T("زیرنویس ترجمه‌شده", "Translated subtitles"), _vm.PersianOn && !SettingsService.Current.Bilingual);
            Subtitles("bilingual", L.T("دوزبانه: ترجمه و متن اصلی", "Bilingual: translation and original"), _vm.PersianOn && SettingsService.Current.Bilingual);
        }
        subCombo.SelectedItem = subCombo.Items.Cast<ComboBoxItem>().First(i => (string)i.Tag == wanted);
        subSection.Children.Add(subCombo);
        panel.Children.Add(subSection);

        // GIF quality options
        var gifSection = new StackPanel { Margin = new Thickness(0, 0, 0, 12), Visibility = Visibility.Collapsed };
        gifSection.Children.Add(new TextBlock { Text = L.T("اندازهٔ تصویر متحرک:", "Size of the animated picture:"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
        var gifCombo = new ComboBox { MinHeight = 36 };
        gifCombo.Items.Add(new ComboBoxItem { Content = L.T("متوسط (عرض ۴۸۰ پیکسل، ۱۲ فریم در ثانیه)", "Medium (480 px wide, 12 fps)"), Tag = (480, 12) });
        gifCombo.Items.Add(new ComboBoxItem { Content = L.T("سبک، برای پیام‌رسان‌ها (عرض ۳۶۰ پیکسل، ۱۰ فریم در ثانیه)", "Light, for messengers (360 px wide, 10 fps)"), Tag = (360, 10) });
        gifCombo.Items.Add(new ComboBoxItem { Content = L.T("بزرگ (عرض ۶۴۰ پیکسل، ۱۵ فریم در ثانیه)", "Large (640 px wide, 15 fps)"), Tag = (640, 15) });
        gifCombo.SelectedIndex = 0;
        gifSection.Children.Add(gifCombo);
        panel.Children.Add(gifSection);

        formatCombo.SelectionChanged += (_, _) =>
        {
            var kind = (formatCombo.SelectedItem as ComboBoxItem)?.Tag is ClipKind k ? k : ClipKind.VideoMp4;
            subSection.Visibility = kind is ClipKind.VideoMp4 or ClipKind.AnimatedGif ? Visibility.Visible : Visibility.Collapsed;
            gifSection.Visibility = kind == ClipKind.AnimatedGif ? Visibility.Visible : Visibility.Collapsed;
        };

        var bar = ToolWindow.Bar(new Thickness(0, 4, 0, 8));
        panel.Children.Add(bar);

        var status = ToolWindow.Dim("");
        panel.Children.Add(status);

        var buttons = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
        string? savedFile = null;
        Button? openFolderBtn = null;
        Button? exportBtn = null;
        var cancelBtn = ToolWindow.Button(L.T("بستن", "Close"), () =>
        {
            if (_running) _cts?.Cancel();
            else Close();
        });

        exportBtn = ToolWindow.Button(L.T("ذخیره…", "Save…"), async () =>
        {
            if (_running) return;
            if (_vm.ClipSource() is not { } src)
            {
                status.Text = L.T("از این پخش نمی‌شود بخشی را برداشت. برای پخش زنده از «ضبط» استفاده کنید.", "A clip can't be taken from this. For live channels use “Record”.");
                return;
            }
            if (!TryParseClock(startBox.Text, out double a)) { status.Text = L.T("زمان شروع خوانده نشد؛ مثلاً ۱:۲۵ بنویسید.", "The start time can't be read. Type it like 1:25."); startBox.Focus(); return; }
            if (!TryParseClock(endBox.Text, out double b)) { status.Text = L.T("زمان پایان خوانده نشد؛ مثلاً ۱:۴۰ بنویسید.", "The end time can't be read. Type it like 1:40."); endBox.Focus(); return; }
            if (_vm.Duration > 0) b = Math.Min(b, _vm.Duration);
            if (b <= a + 0.2) { status.Text = L.T("زمان پایان باید بعد از زمان شروع و داخل فیلم باشد.", "The end must come after the start, inside the film."); endBox.Focus(); return; }
            var kind = (formatCombo.SelectedItem as ComboBoxItem)?.Tag is ClipKind ck ? ck : ClipKind.VideoMp4;
            var (ext, filter) = kind switch
            {
                ClipKind.VideoMp4 => (".mp4", "MP4|*.mp4"),
                ClipKind.AudioM4a => (".m4a", "M4A|*.m4a"),
                ClipKind.AudioMp3 => (".mp3", "MP3|*.mp3"),
                ClipKind.AudioWav => (".wav", "WAV|*.wav"),
                _ => (".gif", "GIF|*.gif"),
            };
            var safeTitle = SanitizeFileName(_vm.Title);
            var dlg = new SaveFileDialog
            {
                Title = L.T("ذخیرهٔ بخشی از فیلم", "Save a clip"),
                InitialDirectory = AppPaths.ClipsDir,
                FileName = $"{safeTitle}_{FormatFileTime(a)}-{FormatFileTime(b)}{ext}",
                Filter = filter,
            };
            if (dlg.ShowDialog(this) != true) return;
            var target = dlg.FileName.EndsWith(ext, StringComparison.OrdinalIgnoreCase) ? dlg.FileName : dlg.FileName + ext;
            try { SafeOutput.Refuse(target, src.Video, src.Audio); }
            catch (InvalidOperationException ex) { status.Text = ex.Message; return; }

            using var cts = _cts = new CancellationTokenSource();
            _running = true;
            exportBtn!.IsEnabled = false;
            cancelBtn.Content = L.T("لغو", "Cancel");
            bar.Value = 0;
            bar.Visibility = Visibility.Visible;
            status.Text = L.T("آماده‌سازی…", "Preparing…");

            string? tempAss = null;
            try
            {
                string subMode = kind is ClipKind.VideoMp4 or ClipKind.AnimatedGif
                    ? ((subCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "none")
                    : "none";
                if (subMode != "none")
                {
                    var ass = await _vm.BuildClipSubtitleAssAsync(subMode, a, b);
                    if (!string.IsNullOrEmpty(ass))
                    {
                        tempAss = Path.Combine(Path.GetTempPath(), "nava-clip-" + Guid.NewGuid().ToString("N")[..8] + ".ass");
                        await File.WriteAllTextAsync(tempAss, ass, new UTF8Encoding(true), cts.Token);
                    }
                }

                var (gifW, gifFps) = (gifCombo.SelectedItem as ComboBoxItem)?.Tag is ValueTuple<int, int> g ? g : (480, 12);
                var prog = new Progress<double>(p =>
                {
                    bar.Value = p;
                    if (_running) status.Text = L.T("در حال ساخت… ", "Making the clip… ") + Fa.Percent(p);
                });
                await ClipExporter.ExportAsync(
                    kind, src.Video, src.Audio, tempAss, target, a, b, _vm.BurnAudioTrack(), gifW, gifFps, src.Headers, prog, cts.Token);

                _running = false; // a late progress report must not write over the result
                savedFile = target;
                bar.Value = 1;
                status.Text = L.T("ذخیره شد: ", "Saved: ") + Fa.Ltr(Path.GetFileName(target)) + L.Sep + Fa.Size(new FileInfo(target).Length);
                if (openFolderBtn != null) openFolderBtn.Visibility = Visibility.Visible;
            }
            catch (OperationCanceledException)
            {
                status.Text = L.T("لغو شد؛ چیزی ذخیره نشد.", "Canceled. Nothing was saved.");
                bar.Visibility = Visibility.Collapsed;
            }
            catch (Exception ex)
            {
                Log.Warn("clip: " + ex.GetType().Name + " " + ex.Message);
                status.Text = L.T("ذخیره نشد: ", "The clip couldn't be saved: ") + ex.Message;
                bar.Visibility = Visibility.Collapsed;
            }
            finally
            {
                if (tempAss != null) try { File.Delete(tempAss); } catch { }
                _running = false;
                exportBtn.IsEnabled = true;
                cancelBtn.Content = L.T("بستن", "Close");
            }
        }, primary: true);

        openFolderBtn = ToolWindow.Button(L.T("نمایش در پوشه", "Show in folder"), () =>
        {
            if (savedFile != null && File.Exists(savedFile))
                try { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + savedFile + "\""); } catch { }
        });
        openFolderBtn.Visibility = Visibility.Collapsed;

        buttons.Children.Add(exportBtn);
        buttons.Children.Add(openFolderBtn);
        buttons.Children.Add(cancelBtn);
        panel.Children.Add(buttons);

        Closing += (_, _) => { if (_running) _cts?.Cancel(); };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && !_running) Close(); };
    }

    internal static string FormatClock(double seconds)
    {
        seconds = Math.Max(0, seconds);
        var ts = TimeSpan.FromSeconds(seconds);
        return ts.TotalHours >= 1
            ? string.Create(CultureInfo.InvariantCulture, $"{(int)ts.TotalHours}:{ts.Minutes:00}:{ts.Seconds:00}.{ts.Milliseconds / 100}")
            : string.Create(CultureInfo.InvariantCulture, $"{ts.Minutes:00}:{ts.Seconds:00}.{ts.Milliseconds / 100}");
    }

    internal static bool TryParseClock(string text, out double seconds)
    {
        seconds = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        // Convert Persian/Arabic digits if typed
        var sb = new StringBuilder(text.Length);
        foreach (var ch in text.Trim())
        {
            if (ch is >= '۰' and <= '۹') sb.Append((char)('0' + (ch - '۰')));
            else if (ch is >= '٠' and <= '٩') sb.Append((char)('0' + (ch - '٠')));
            else if (ch == '٫') sb.Append('.');
            else sb.Append(ch);
        }
        var clean = sb.ToString();
        var parts = clean.Split(':');
        if (parts.Length == 1)
            return double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out seconds) && seconds >= 0;
        if (parts.Length == 2 && int.TryParse(parts[0], out int m) && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double s))
        {
            seconds = m * 60 + s;
            return seconds >= 0;
        }
        if (parts.Length == 3 && int.TryParse(parts[0], out int h) && int.TryParse(parts[1], out int m2) && double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double s2))
        {
            seconds = h * 3600 + m2 * 60 + s2;
            return seconds >= 0;
        }
        return false;
    }

    private static string FormatFileTime(double s)
    {
        var ts = TimeSpan.FromSeconds(Math.Max(0, s));
        return ts.TotalHours >= 1 ? $"{(int)ts.TotalHours}h{ts.Minutes:00}m{ts.Seconds:00}s" : $"{ts.Minutes:00}m{ts.Seconds:00}s";
    }

    internal static string SanitizeFileName(string? name)
    {
        var raw = string.IsNullOrWhiteSpace(name) ? "NavaClip" : name.Trim();
        foreach (var bad in Path.GetInvalidFileNameChars()) raw = raw.Replace(bad, '_');
        return raw.Length > 48 ? raw[..48].Trim() : raw;
    }
}
