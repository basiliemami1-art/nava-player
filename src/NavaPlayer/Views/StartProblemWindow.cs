using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NavaPlayer.Controls;
using NavaPlayer.Services;

namespace NavaPlayer.Views;

/// <summary>Nava cannot open: says why and what to do, instead of a program that runs without a window.</summary>
public sealed class StartProblemWindow : Window
{
    private const string Engine = "libmpv-2.dll";

    private StartProblemWindow(string heading, string text, string detail)
    {
        Title = "Nava Player";
        Width = 520;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FlowDirection = L.Flow;
        SetResourceReference(BackgroundProperty, "Bg1");
        SetResourceReference(ForegroundProperty, "Text");
        SetResourceReference(FontFamilyProperty, "UiFont");

        var root = new Grid { Margin = new Thickness(26, 24, 26, 22) };
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        root.ColumnDefinitions.Add(new ColumnDefinition());
        Content = root;

        var sign = new TextBlock { Text = Glyphs.Warning, FontSize = 26, Margin = new Thickness(0, 2, 16, 0), VerticalAlignment = VerticalAlignment.Top };
        sign.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        sign.SetResourceReference(TextBlock.ForegroundProperty, "Warning");
        AutomationProperties.SetName(sign, L.T("هشدار", "Warning"));
        root.Children.Add(sign);

        var body = new StackPanel();
        Grid.SetColumn(body, 1);
        root.Children.Add(body);
        body.Children.Add(new TextBlock { Text = heading, FontSize = 17, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        var what = ToolWindow.Dim(text);
        what.FontSize = 14;
        what.LineHeight = 23;
        what.Margin = new Thickness(0, 10, 0, 0);
        body.Children.Add(what);
        if (detail.Length > 0)
        {
            var small = ToolWindow.Dim(detail);
            small.FontSize = 12;
            small.Margin = new Thickness(0, 10, 0, 0);
            Bidi.SetAuto(small, "Keep");
            body.Children.Add(small);
        }
        var buttons = new WrapPanel { Margin = new Thickness(0, 20, 0, 0) };
        body.Children.Add(buttons);
        var get = ToolWindow.Button(L.T("دریافت دوبارهٔ نوا", "Download Nava again"), () => WebLinks.Open(AppUpdate.Releases + "/latest"), primary: true);
        buttons.Children.Add(get);
        buttons.Children.Add(ToolWindow.Button(L.T("بستن", "Close"), Close));
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Loaded += (_, _) => { Activate(); get.Focus(); };
    }

    /// <summary>The part that plays films is there and can be loaded. Otherwise says so, waits until it is read, and returns false.</summary>
    public static bool EngineReady()
    {
        if (NativeLibrary.TryLoad(Engine, typeof(StartProblemWindow).Assembly, null, out _)) return true;
        bool there = File.Exists(Path.Combine(AppContext.BaseDirectory, Engine));
        Log.Error("the playback engine is " + (there ? "damaged" : "missing"));
        Tell(there ? L.T("موتور پخش نوا باز نشد", "Nava's playback engine could not be opened") : L.T("موتور پخش نوا پیدا نشد", "Nava's playback engine is missing"),
            (there
                ? L.T("یکی از فایل‌های برنامه آسیب دیده یا کامل نیست، و بدون آن هیچ فیلمی پخش نمی‌شود.", "One of the program's files is damaged or incomplete, and nothing can be played without it.")
                : L.T("یکی از فایل‌های برنامه سر جایش نیست، و بدون آن هیچ فیلمی پخش نمی‌شود. شاید آنتی‌ویروس آن را برداشته یا فایل ZIP کامل باز نشده است.",
                      "One of the program's files is not there, and nothing can be played without it. An antivirus may have removed it, or the ZIP was not fully extracted."))
            + " " + L.T("نوا را دوباره نصب کنید؛ تنظیمات و تاریخچهٔ شما می‌ماند.", "Install Nava again; your settings and history stay."),
            L.T("فایل: ", "File: ") + Fa.Ltr(Engine));
        return false;
    }

    /// <summary>Anything else that keeps the window from opening.</summary>
    public static void Tell(Exception ex) =>
        Tell(L.T("نوا باز نشد", "Nava could not open"),
            L.T("هنگام شروع برنامه خطایی پیش آمد. اگر با باز کردن دوباره هم تکرار شد، نوا را دوباره نصب کنید؛ تنظیمات و تاریخچهٔ شما می‌ماند.",
                "Something went wrong while starting. If it happens again, install Nava again; your settings and history stay."),
            Log.Redact(ex.GetBaseException().Message));

    private static void Tell(string heading, string text, string detail)
    {
        try { new StartProblemWindow(heading, text, detail).ShowDialog(); }
        catch (Exception ex)
        {
            // not even the look of the program could be loaded: Windows' own message still works
            Log.Error("the message about the start failed", ex);
            MessageBox.Show(text + (detail.Length > 0 ? "\n\n" + detail : ""), heading, MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.OK,
                L.En ? MessageBoxOptions.None : MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign);
        }
    }
}
