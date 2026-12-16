using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Microsoft.Win32;
using NavaPlayer.Playback;
using NavaPlayer.Subtitles;

namespace NavaPlayer.Views;

public sealed class SubtitleEditorWindow : Window
{
    private readonly PlayerViewModel _vm;
    private readonly string? _mediaSource;
    private readonly ObservableCollection<EditableCue> _cues = new();
    private readonly DataGrid _grid = new();
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 4) };
    private readonly TextBox _s1 = new(), _v1 = new(), _s2 = new(), _v2 = new();
    private List<SubtitleCue> _original = new();
    public SubtitleEditorWindow(MainWindow owner)
    {
        _vm = owner.Vm; _mediaSource = _vm.Current?.Source;
        Owner = owner; Title = L.T("ویرایش و همگام‌سازی زیرنویس", "Edit and sync subtitles"); Width = Math.Min(1040, SystemParameters.WorkArea.Width * .9); Height = Math.Min(740, SystemParameters.WorkArea.Height * .9);
        MinWidth = 580; MinHeight = 440; WindowStartupLocation = WindowStartupLocation.CenterOwner; FlowDirection = L.Flow;
        SetResourceReference(BackgroundProperty, "Bg1"); SetResourceReference(ForegroundProperty, "Text"); SetResourceReference(FontFamilyProperty, "UiFont");
        var root = new DockPanel { Margin = new Thickness(18) }; Content = root;
        var tools = new WrapPanel(); DockPanel.SetDock(tools, Dock.Top); root.Children.Add(tools);
        Button Button(string text, Action run)
        {
            var button = new Button { Content = text, Margin = new Thickness(0, 0, 8, 8) }; button.SetResourceReference(StyleProperty, "SecondaryButton");
            button.Click += (_, _) => { try { if (!_grid.CommitEdit(DataGridEditingUnit.Cell, true) || !_grid.CommitEdit(DataGridEditingUnit.Row, true)) throw new ArgumentException(L.T("مقدار ردیف ویرایش‌شده معتبر نیست.", "The edited row's value isn't valid.")); run(); } catch (Exception ex) { _status.Text = ex.Message; } }; return button;
        }
        tools.Children.Add(Button(L.T("باز کردن فایل…", "Open file…"), async () => { var dlg = new OpenFileDialog { Filter = L.T("زیرنویس متنی|*.srt;*.ass;*.ssa;*.vtt;*.json3", "Text subtitles|*.srt;*.ass;*.ssa;*.vtt;*.json3") }; if (dlg.ShowDialog(this) == true) try { LoadCues(await Task.Run(() => SubtitleParser.ParseFile(dlg.FileName))); } catch (Exception ex) { _status.Text = ex.Message; } }));
        tools.Children.Add(Button(L.T("رفتن به جمله", "Go to line"), () => { if (_grid.SelectedItem is EditableCue cue) _vm.Seek(cue.Start); }));
        tools.Children.Add(Button(L.T("اعمال روی ویدیو", "Apply to the video"), async () => { try { if (_mediaSource == null) throw new InvalidOperationException(L.T("رسانه‌ای باز نیست.", "No media is open.")); await _vm.ApplyEditedSubtitlesAsync(_mediaSource, SubtitleDocument.Validate(_cues)); _status.Text = L.T("ویرایش ذخیره و روی ویدیو اعمال شد؛ فایل اصلی دست‌نخورده ماند.", "The edit was saved and applied to the video; the original file is untouched."); } catch (Exception ex) { _status.Text = ex.Message; } }));
        tools.Children.Add(Button(L.T("خروجی SRT…", "Export SRT…"), () => { var cues = SubtitleDocument.Validate(_cues); var dlg = new SaveFileDialog { Filter = "SRT subtitle|*.srt", FileName = "edited-subtitle.srt" }; if (dlg.ShowDialog(this) == true) { File.WriteAllText(dlg.FileName, SubtitleParser.ToSrt(cues), new UTF8Encoding(true)); _status.Text = L.T("خروجی ذخیره شد.", "Export saved."); } }));
        tools.Children.Add(Button(L.T("بازگرداندن متن اولیه", "Restore the original text"), () => Replace(_original)));
        var bottom = new StackPanel(); DockPanel.SetDock(bottom, Dock.Bottom); root.Children.Add(bottom);
        bottom.Children.Add(_status);
        bottom.Children.Add(new TextBlock { Text = L.T("همگام‌سازی دو نقطه‌ای: جمله‌ای نزدیک ابتدا و جمله‌ای نزدیک انتها را با زمان واقعی گفتار در ویدیو مشخص کنید.", "Two-point sync: set a line near the start and a line near the end to the real time of the speech in the video."), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 8) });
        var anchors = new WrapPanel(); bottom.Children.Add(anchors);
        void Field(string title, TextBox box) { anchors.Children.Add(new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 8) }); box.Width = 110; box.Text = "0"; box.FlowDirection = FlowDirection.LeftToRight; box.Margin = new Thickness(0, 0, 10, 8); anchors.Children.Add(box); }
        Field(L.T("زیرنویس ۱", "Subtitle 1"), _s1); Field(L.T("ویدیو ۱", "Video 1"), _v1); Field(L.T("زیرنویس ۲", "Subtitle 2"), _s2); Field(L.T("ویدیو ۲", "Video 2"), _v2);
        var timing = new WrapPanel(); bottom.Children.Add(timing);
        void Capture(TextBox sub, TextBox video) { if (_grid.SelectedItem is not EditableCue cue) throw new InvalidOperationException(L.T("ابتدا یک جمله انتخاب کنید.", "Choose a line first.")); sub.Text = cue.Start.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture); video.Text = _vm.Position.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture); }
        timing.Children.Add(Button(L.T("ثبت نقطهٔ اول از انتخاب و پخش", "Set point 1 from the selection and playback"), () => Capture(_s1, _v1)));
        timing.Children.Add(Button(L.T("ثبت نقطهٔ دوم از انتخاب و پخش", "Set point 2 from the selection and playback"), () => Capture(_s2, _v2)));
        timing.Children.Add(Button(L.T("اصلاح زمان‌بندی", "Fix the timing"), () =>
        {
            var (ratio, offset) = SubtitleDocument.TwoPoints(SubtitleDocument.ParseTime(_s1.Text), SubtitleDocument.ParseTime(_v1.Text), SubtitleDocument.ParseTime(_s2.Text), SubtitleDocument.ParseTime(_v2.Text));
            var current = SubtitleDocument.Validate(_cues);
            Replace(current.Select(c => new SubtitleCue(Math.Max(0, c.Start * ratio + offset), Math.Max(.001, c.End * ratio + offset), c.Text)).Where(c => c.End > c.Start).ToList());
            _status.Text = L.T("زمان‌بندی اصلاح شد؛ برای مشاهده «اعمال روی ویدیو» را بزنید.", "Timing fixed; press “Apply to the video” to see it.");
        }));
        _grid.ItemsSource = _cues; _grid.AutoGenerateColumns = false; _grid.CanUserAddRows = true; _grid.CanUserDeleteRows = true;
        _grid.EnableRowVirtualization = true; _grid.GridLinesVisibility = DataGridGridLinesVisibility.Horizontal;
        _grid.SetResourceReference(BackgroundProperty, "Bg2"); _grid.SetResourceReference(ForegroundProperty, "Text"); _grid.SetResourceReference(DataGrid.RowBackgroundProperty, "Bg2");
        var header = new Style(typeof(System.Windows.Controls.Primitives.DataGridColumnHeader));
        header.Setters.Add(new Setter(BackgroundProperty, FindResource("Bg3"))); header.Setters.Add(new Setter(ForegroundProperty, FindResource("Text"))); header.Setters.Add(new Setter(PaddingProperty, new Thickness(10)));
        _grid.Resources[typeof(System.Windows.Controls.Primitives.DataGridColumnHeader)] = header;
        var rowHeader = new Style(typeof(System.Windows.Controls.Primitives.DataGridRowHeader)); rowHeader.Setters.Add(new Setter(BackgroundProperty, FindResource("Bg3"))); _grid.Resources[typeof(System.Windows.Controls.Primitives.DataGridRowHeader)] = rowHeader;
        _grid.Columns.Add(new DataGridTextColumn { Header = L.T("شروع (ثانیه)", "Start (s)"), Binding = new Binding("Start") { StringFormat = "0.###", UpdateSourceTrigger = UpdateSourceTrigger.LostFocus, ValidatesOnExceptions = true }, Width = 110 });
        _grid.Columns.Add(new DataGridTextColumn { Header = L.T("پایان (ثانیه)", "End (s)"), Binding = new Binding("End") { StringFormat = "0.###", UpdateSourceTrigger = UpdateSourceTrigger.LostFocus, ValidatesOnExceptions = true }, Width = 110 });
        var editor = new Style(typeof(TextBox)); editor.Setters.Add(new Setter(TextBox.AcceptsReturnProperty, true)); editor.Setters.Add(new Setter(TextBox.TextWrappingProperty, TextWrapping.Wrap));
        var display = new Style(typeof(TextBlock));
        display.Setters.Add(new Setter(Controls.Bidi.AutoProperty, "Right"));
        editor.Setters.Add(new EventSetter(FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, _) =>
        {
            var field = (TextBox)sender;
            field.FlowDirection = string.IsNullOrWhiteSpace(field.Text) ? TargetLanguage.Flow :
                MainWindow.StartsRtl(field.Text) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        })));
        _grid.Columns.Add(new DataGridTextColumn { ElementStyle = display, Header = L.T("متن (قابل ویرایش)", "Text (editable)"), Binding = new Binding("Text") { UpdateSourceTrigger = UpdateSourceTrigger.LostFocus }, Width = new DataGridLength(1, DataGridLengthUnitType.Star), EditingElementStyle = editor });
        root.Children.Add(_grid);
        Loaded += async (_, _) => { try { _status.Text = L.T("خواندن زیرنویس انتخاب‌شده…", "Reading the selected subtitles…"); var cues = await _vm.ReadEditableSubtitlesAsync(); if (cues?.Count > 0) LoadCues(cues); else _status.Text = L.T("زیرنویس متنی قابل خواندن پیدا نشد؛ یک فایل باز کنید. زیرنویس تصویری نیاز به OCR دارد.", "No readable text subtitles found; open a file. Image subtitles need OCR."); } catch (Exception ex) { _status.Text = ex.Message; } };
    }
    private void LoadCues(List<SubtitleCue> cues) { _original = cues.ToList(); Replace(cues); _status.Text = Services.Fa.Num(cues.Count) + L.T(" جمله؛ ویرایش در نسخهٔ جدا ذخیره می‌شود.", " lines; edits are saved in a separate copy."); }
    private void Replace(List<SubtitleCue> cues) { _cues.Clear(); foreach (var cue in cues) _cues.Add(new EditableCue { Start = cue.Start, End = cue.End, Text = cue.Text }); }
}
