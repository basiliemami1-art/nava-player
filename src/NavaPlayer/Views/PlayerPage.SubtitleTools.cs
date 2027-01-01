using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using Microsoft.Win32;
using NavaPlayer.Playback;
using NavaPlayer.Services;
using NavaPlayer.Translation;

namespace NavaPlayer.Views;

/// <summary>The subtitle tools on the player: correcting a line, another style, dialogue search, export,
/// the reading-rules check and the clickable words of learning mode.</summary>
public partial class PlayerPage
{
    private static readonly Regex WordToken = new(@"[A-Za-z][A-Za-z'’\-]*[A-Za-z]|[A-Za-z]|[^A-Za-z]+", RegexOptions.Compiled);

    /// <summary>The subtitle tools as a menu (right-click on the video, and the drawer).</summary>
    public MenuItem SubtitleToolsMenu()
    {
        MenuItem Item(string header, Action act, bool enabled = true, bool? check = null, string? gesture = null)
        {
            var mi = new MenuItem { Header = header, IsEnabled = enabled, InputGestureText = gesture ?? "" };
            if (check != null) { mi.IsCheckable = true; mi.IsChecked = check.Value; }
            mi.Click += (_, _) => act();
            return mi;
        }
        var root = new MenuItem { Header = L.T("ابزار زیرنویس", "Subtitle tools"), Icon = new TextBlock { Text = Controls.Glyphs.Code(0xE8D2) } };
        var unit = _vm.PersianLineOnScreen();
        root.Items.Add(Item(L.T("اصلاح ترجمهٔ این خط…", "Correct this line's translation…"), () => OpenCorrection(unit), unit != null, null, "Ctrl+E"));
        bool canRestyle = _vm.CanRestyle;
        foreach (var (scene, header) in new[] { (true, L.T("ترجمهٔ دوبارهٔ این صحنه با لحن", "Retranslate this scene in a tone")), (false, L.T("ترجمهٔ دوبارهٔ کل فیلم با لحن", "Retranslate the whole film in a tone")) })
        {
            var sub = new MenuItem { Header = header, IsEnabled = canRestyle };
            foreach (var (id, label) in PlayerViewModel.TranslationStyles)
            {
                var styleId = id;
                sub.Items.Add(Item(label, () => _vm.RestylePersian(styleId, scene), true, _vm.CurrentTranslationStyle == id && !scene ? true : null));
            }
            root.Items.Add(sub);
        }
        root.Items.Add(new Separator());
        root.Items.Add(Item(L.T("جستجو در دیالوگ‌ها…", "Search the dialogue…"), OpenDialogueSearch, true, null, "Ctrl+F"));
        root.Items.Add(Item(L.T("حالت یادگیری زبان (کلیک روی کلمه‌ها)", "Language-learning mode (click on words)"), () => _vm.LearningMode = !_vm.LearningMode, true, _vm.LearningMode, "W"));
        root.Items.Add(Item(L.T("فهرست واژه‌های من…", "My word list…"), () => new VocabularyWindow(_window).Show()));
        root.Items.Add(new Separator());
        root.Items.Add(Item(L.T("حذف توضیحات ناشنوایان ([موسیقی]، نام گوینده)", "Remove hearing-impaired notes ([music], speaker names)"), () => _vm.SetCleanSdh(!SettingsService.Current.SubtitleCleanSdh), true, SettingsService.Current.SubtitleCleanSdh));
        root.Items.Add(Item(L.T("بررسی و اصلاح کیفیت زیرنویس…", "Check and fix subtitle quality…"), () => _ = CheckSubtitleQualityAsync()));
        root.Items.Add(Item(L.T("خروجی زیرنویس دوزبانه یا ویدیو با زیرنویس…", "Export bilingual subtitles or a video with subtitles…"), ExportBilingual, _vm.PersianOn));
        return root;
    }

    public void OpenCorrection(TranslationUnit? unit = null)
    {
        unit ??= _vm.PersianLineOnScreen();
        if (unit == null) { _vm.ShowMessage("", L.T("اکنون خط ترجمه‌شده‌ای روی صفحه نیست", "No translated line is on screen right now")); return; }
        bool wasPlaying = !_vm.IsPaused;
        if (wasPlaying) _vm.PlayPause();
        new CorrectionWindow(_window, unit).ShowDialog();
        if (wasPlaying && _vm.IsPaused) _vm.PlayPause();
    }

    private DialogueSearchWindow? _dialogueSearch;

    public void OpenDialogueSearch()
    {
        if (!_vm.HasMedia) return;
        if (_dialogueSearch is { IsLoaded: true }) { _dialogueSearch.Activate(); return; }
        _dialogueSearch = new DialogueSearchWindow(_window);
        _dialogueSearch.Closed += (_, _) => _dialogueSearch = null;
        _dialogueSearch.Show();
    }

    public async Task CheckSubtitleQualityAsync()
    {
        var report = await _vm.FixSubtitleQualityAsync(apply: false);
        bool fixable = !report.Contains('✓') && !report.StartsWith(L.T("زیرنویس متنی", "Text subtitles"));
        if (!fixable) { MessageBox.Show(_window, report, L.T("کیفیت زیرنویس", "Subtitle quality"), MessageBoxButton.OK, MessageBoxImage.Information, MessageBoxResult.OK, L.BoxOptions); return; }
        var answer = MessageBox.Show(_window, report + L.T("\n\nاصلاح خودکار انجام شود؟ (متن خط‌ها عوض نمی‌شود؛ فقط زمان‌بندی، شکستن خط‌های بلند و حذف خط‌های خالی و تکراری. فایل اصلی دست‌نخورده می‌ماند.)", "\n\nFix automatically? (The text of the lines doesn't change; only timing, splitting long lines and removing empty and duplicate lines. The original file stays untouched.)"),
            L.T("کیفیت زیرنویس", "Subtitle quality"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes, L.BoxOptions);
        if (answer != MessageBoxResult.Yes) return;
        try { _vm.ShowMessage("", await _vm.FixSubtitleQualityAsync(apply: true)); }
        catch (Exception ex) { _vm.ShowMessage("", ex.Message); }
    }

    public void ExportBilingual()
    {
        var (dir, name) = _vm.SuggestPersianSrtPath();
        var langSrt = "." + TargetLanguage.Current.Short + ".srt";
        var stem = name.EndsWith(langSrt) ? name[..^langSrt.Length] : Path.GetFileNameWithoutExtension(name);
        var burn = _vm.BurnSource();
        var dlg = new SaveFileDialog
        {
            Filter = L.T("زیرنویس دوزبانهٔ SRT|*.srt|زیرنویس دوزبانهٔ ASS (ترجمه و متن اصلی با دو اندازه)|*.ass", "Bilingual SRT subtitles|*.srt|Bilingual ASS subtitles (translation and original in two sizes)|*.ass") + (burn != null ? L.T("|ویدیو MP4 با زیرنویس دوزبانهٔ چسبیده|*.mp4|ویدیو MP4 با زیرنویس ترجمه‌شدهٔ چسبیده|*.mp4", "|MP4 video with burned-in bilingual subtitles|*.mp4|MP4 video with burned-in translated subtitles|*.mp4") : ""),
            FileName = stem + ".bilingual." + TargetLanguage.Current.Short,
            InitialDirectory = dir ?? "",
        };
        if (dlg.ShowDialog(_window) != true) return;
        bool video = dlg.FilterIndex >= 3;
        bool ass = dlg.FilterIndex != 1;
        var built = dlg.FilterIndex == 4 ? PersianOnlyAss() : _vm.BuildBilingual(ass);
        if (built == null) { _vm.ShowMessage("", L.T("هنوز خطی ترجمه نشده است", "No line has been translated yet")); return; }
        if (!video)
        {
            File.WriteAllText(dlg.FileName, built.Value.Text, new UTF8Encoding(true));
            _vm.ShowMessage("", L.T($"{Fa.Num(built.Value.Count)} خط دوزبانه ذخیره شد: {Fa.Ltr(Path.GetFileName(dlg.FileName))}", $"{Fa.Num(built.Value.Count)} bilingual lines saved: {Path.GetFileName(dlg.FileName)}"));
            return;
        }
        if (burn == null) return;
        var file = dlg.FileName.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase) ? dlg.FileName : dlg.FileName + ".mp4";
        new BurnWindow(_window, burn.Value, built.Value.Text, file).Show();
    }

    /// <summary>Only the Persian lines, in the same look as on screen (for a burned-in copy).</summary>
    private (string Text, int Count)? PersianOnlyAss()
    {
        var both = _vm.BuildBilingual(true);
        if (both == null) return null;
        var lines = both.Value.Text.Split('\n').Where(l => !l.StartsWith("Dialogue: 0,", StringComparison.Ordinal) || l.Contains(",Fa,,"));
        return (string.Join("\n", lines), both.Value.Count);
    }

    // ------------------------------------------------------------------ learning mode

    private void UpdateOrigWords()
    {
        var text = _vm.OriginalText;
        bool learn = SettingsService.Current.LearningMode;
        SubtitleStack.IsHitTestVisible = learn && text != null;
        FaBox.IsHitTestVisible = false;
        OrigText.Inlines.Clear();
        if (text == null) return;
        if (!learn) { OrigText.Text = text; return; }
        foreach (Match m in WordToken.Matches(text))
        {
            var run = new Run(m.Value);
            if (char.IsLetter(m.Value[0]))
            {
                var word = m.Value.Trim('\'', '’', '-');
                run.Cursor = Cursors.Hand;
                run.MouseEnter += (_, _) => run.TextDecorations = TextDecorations.Underline;
                run.MouseLeave += (_, _) => run.TextDecorations = null;
                run.MouseLeftButtonDown += (_, e) =>
                {
                    e.Handled = true;
                    OpenWord(word, text, e.GetPosition(OrigText));
                };
            }
            OrigText.Inlines.Add(run);
        }
    }

    private void OpenWord(string word, string sentence, Point at)
    {
        if (!_vm.IsPaused) _vm.PlayPause(); // reading the meaning: the film waits
        var screen = OrigText.PointToScreen(at);
        if (PresentationSource.FromVisual(this)?.CompositionTarget is { } target) screen = target.TransformFromDevice.Transform(screen);
        new WordWindow(_window, word, sentence, screen).Show();
    }
}
