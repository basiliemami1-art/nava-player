using System.Globalization;
using System.Windows;
using System.Windows.Markup;

namespace NavaPlayer.Services;

/// <summary>
/// The interface language: English or Persian, chosen in Settings and applied at the next start
/// (every window, its layout direction and its font follow it). Texts sit in the code in both
/// languages, side by side, so each English line can be read against the Persian it replaces.
/// </summary>
public static class L
{
    /// <summary>The interface is in English (left to right); otherwise Persian (right to left).</summary>
    public static bool En { get; private set; } = true;

    /// <summary>"en" or "fa".</summary>
    public static string Code => En ? "en" : "fa";

    public static FlowDirection Flow => En ? FlowDirection.LeftToRight : FlowDirection.RightToLeft;
    /// <summary>
    /// Separator for meta lines ("2 results · 0 unavailable"). Persian uses its comma: a middle dot next to
    /// a Persian digit reads as the digit zero (۰). The RLMs keep a Latin word and the Persian digits after
    /// it in their own runs.
    /// </summary>
    public static string Sep => En ? " · " : "\u200F، \u200F";

    /// <summary>For left-to-right text (names, addresses) placed on the interface's start edge. The Persian layout
    /// was tuned with <c>Right</c> on such elements; in the English UI the start edge is the left.</summary>
    public static HorizontalAlignment LatinStart => En ? HorizontalAlignment.Left : HorizontalAlignment.Right;

    /// <summary>The culture for formatting dates and numbers shown to the viewer.</summary>
    public static CultureInfo Culture => En ? CultureInfo.GetCultureInfo("en-US") : CultureInfo.GetCultureInfo("fa-IR");

    /// <summary>The text in the interface language.</summary>
    public static string T(string fa, string en) => En ? en : fa;

    /// <summary>Set once at start-up, before the first window opens.</summary>
    public static void Init(string? code) => En = !string.Equals(code, "fa", StringComparison.OrdinalIgnoreCase);

    /// <summary>"Nava" / «نوا».</summary>
    /// <summary>Message-box reading order for the interface language.</summary>
    public static System.Windows.MessageBoxOptions BoxOptions =>
        En ? System.Windows.MessageBoxOptions.None : System.Windows.MessageBoxOptions.RtlReading | System.Windows.MessageBoxOptions.RightAlign;

    public static string AppName => En ? "Nava Player" : "نوا پلیر";
}

/// <summary>
/// XAML: <c>Text="{l:T 'متن فارسی', 'English text'}"</c>. Resolved once, when the element loads;
/// the language changes only with a restart.
/// </summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class TExtension : MarkupExtension
{
    public TExtension() { }
    public TExtension(string fa, string en) { Fa = fa; En = en; }

    public string Fa { get; set; } = "";
    public string En { get; set; } = "";

    public override object ProvideValue(IServiceProvider serviceProvider) => L.En ? En : Services.Fa.KeepTokens(Fa);
}
