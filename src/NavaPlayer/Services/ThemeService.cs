using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using NavaPlayer.Interop;

namespace NavaPlayer.Services;

/// <summary>A complete skin: palette + shape tokens. Every brush in the UI is looked up dynamically.</summary>
public sealed record Skin(
    string Id,
    string Name,
    string Tagline,
    bool IsLight,
    Color Bg0, Color Bg1, Color Bg2, Color Bg3, Color Bg4,
    Color Stroke, Color Text, Color TextDim, Color TextFaint,
    Color Accent, Color Accent2,
    Color GlowA, Color GlowB,
    double Radius = 14,
    bool FloatingBar = true);

public static class ThemeService
{
    private static ResourceDictionary? _current;

    public static event Action? SkinChanged;

    private static Skin? _currentSkin;

    public static Skin Current
    {
        get => _currentSkin ?? _skins[0];
        private set => _currentSkin = value;
    }

    public const string SystemSkinId = "system";

    /// <summary>All skins; the first one follows Windows (light/dark app mode + accent colour).</summary>
    public static IReadOnlyList<Skin> Skins => new[] { BuildSystemSkin() }.Concat(_skins).ToArray();

    private static Windows.UI.ViewManagement.UISettings? _uiSettings;

    private static readonly Skin[] _skins =
    {
        new("nava", L.T("نوا", "Nava"), L.T("فیروزه و لاجورد، رنگ کاشی", "Turquoise and lapis tiles"), false,
            C("#050811"), C("#0A101E"), C("#121A2C"), C("#1B2540"), C("#283455"),
            C("#202B46"), C("#F3F6FD"), C("#B0BBD3"), C("#8B97B4"),
            C("#35D6C5"), C("#5B8CFF"), C("#12A594"), C("#2F56D9"), 16),
        new("midnight", L.T("نیمه‌شب", "Midnight"), L.T("بنفش و فیروزه‌ای روی سرمه‌ای عمیق", "Violet and teal on deep navy"), false,
            C("#08090E"), C("#0E1017"), C("#151822"), C("#1D2130"), C("#262B3D"),
            C("#232838"), C("#F3F5FA"), C("#A4AABC"), C("#6A7188"),
            C("#8E72FF"), C("#22D3EE"), C("#6D4DFF"), C("#0EA5C6")),
        new("aurora", L.T("شفق قطبی", "Aurora"), L.T("سبز زمردی و آبی یخی", "Emerald green and icy blue"), false,
            C("#060D0C"), C("#0B1513"), C("#111E1B"), C("#182824"), C("#20342F"),
            C("#1C2C28"), C("#EEF7F4"), C("#9DB5AE"), C("#657D76"),
            C("#10B981"), C("#38BDF8"), C("#059669"), C("#0284C7")),
        new("sunset", L.T("غروب", "Sunset"), L.T("مرجانی گرم و کهربایی", "Warm coral and amber"), false,
            C("#0E0909"), C("#160F0F"), C("#1F1515"), C("#2A1C1C"), C("#362424"),
            C("#2C1E1E"), C("#FBF3F1"), C("#BFA8A4"), C("#86706C"),
            C("#FF5E62"), C("#FFB347"), C("#E4405F"), C("#F59E0B")),
        new("ocean", L.T("اقیانوس", "Ocean"), L.T("آبی عمیق با درخشش فیروزه‌ای", "Deep blue with a turquoise glow"), false,
            C("#050B14"), C("#09121F"), C("#0E1A2B"), C("#142338"), C("#1B2E48"),
            C("#172740"), C("#EEF4FC"), C("#9CB0C9"), C("#627690"),
            C("#3B82F6"), C("#06B6D4"), C("#2563EB"), C("#0891B2")),
        new("rose", L.T("رز شب", "Night Rose"), L.T("صورتی و ارغوانی", "Pink and purple"), false,
            C("#0D080C"), C("#150D13"), C("#1E131B"), C("#291A25"), C("#352231"),
            C("#2B1B27"), C("#FAF1F6"), C("#BEA2B3"), C("#86697A"),
            C("#F43F5E"), C("#A855F7"), C("#DB2777"), C("#7C3AED")),
        new("gold", L.T("طلایی", "Gold"), L.T("کهربایی کلاسیک روی ذغالی", "Classic amber on charcoal"), false,
            C("#0C0B08"), C("#14120D"), C("#1C1913"), C("#26221A"), C("#312C21"),
            C("#29241A"), C("#FAF6EC"), C("#BDB39B"), C("#857B64"),
            C("#F59E0B"), C("#FDE047"), C("#D97706"), C("#CA8A04"), 10, false),
        new("graphite", L.T("گرافیت", "Graphite"), L.T("مینیمال و تک‌رنگ", "Minimal and monochrome"), false,
            C("#0B0B0C"), C("#121214"), C("#19191C"), C("#222226"), C("#2C2C31"),
            C("#26262A"), C("#F4F4F5"), C("#A1A1AA"), C("#6B6B74"),
            C("#E4E4E7"), C("#A1A1AA"), C("#3F3F46"), C("#27272A"), 8, false),
        new("pearl", L.T("مروارید", "Pearl"), L.T("روشن، تمیز و آرام", "Light, clean and calm"), true,
            C("#F3F4F8"), C("#FFFFFF"), C("#FFFFFF"), C("#ECEEF4"), C("#E1E4EE"),
            C("#E2E5EE"), C("#12141C"), C("#565D70"), C("#8A90A2"),
            C("#5646EC"), C("#D3257A"), C("#A5B4FC"), C("#F9A8D4")),
        new("sakura", L.T("شکوفه", "Blossom"), L.T("روشن با صورتی ملایم", "Light with a soft pink"), true,
            C("#FBF5F7"), C("#FFFFFF"), C("#FFFFFF"), C("#F6E9EE"), C("#EFDCE4"),
            C("#EFDFE6"), C("#1F1519"), C("#6E5560"), C("#9C8490"),
            C("#D11A6B"), C("#C2470A"), C("#FBCFE8"), C("#FED7AA")),
    };

    private static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    private static Color WithAlpha(Color c, byte a) => Color.FromArgb(a, c.R, c.G, c.B);

    private static Color Mix(Color a, Color b, double t) => Color.FromArgb(
        (byte)(a.A + (b.A - a.A) * t), (byte)(a.R + (b.R - a.R) * t),
        (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    /// <summary>Windows' high-contrast mode is on (or a check pretends it is).</summary>
    public static bool HighContrast => TestHighContrast ?? SystemParameters.HighContrast;
    internal static bool? TestHighContrast { get; set; }

    /// <summary>
    /// The viewer's own Windows contrast theme: its window, text and highlight colours, visible borders and no
    /// glow or gradient. It replaces the chosen skin for as long as the mode is on; the choice itself is kept.
    /// </summary>
    private static Skin BuildHighContrastSkin()
    {
        Color window = SystemColors.WindowColor, text = SystemColors.WindowTextColor, highlight = SystemColors.HighlightColor;
        bool light = Luminance(window) > 0.5;
        return new Skin("contrast", L.T("پرکنتراست ویندوز", "Windows high contrast"), "", light,
            window, window, window, Mix(window, text, 0.12), Mix(window, text, 0.22),
            text, text, text, text, highlight, highlight, Colors.Transparent, Colors.Transparent, 6, false);
    }

    private static bool _watchingContrast;

    /// <summary>The contrast theme can be switched on or off (Alt+Shift+PrtScn) while Nava is open.</summary>
    private static void WatchHighContrast()
    {
        if (_watchingContrast) return;
        _watchingContrast = true;
        SystemParameters.StaticPropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SystemParameters.HighContrast))
                Application.Current?.Dispatcher.BeginInvoke(() => Apply(SettingsService.Current.Skin, SettingsService.Current.Translucent));
        };
    }

    public static Skin Find(string? id) =>
        HighContrast ? BuildHighContrastSkin() : id == SystemSkinId ? BuildSystemSkin() : _skins.FirstOrDefault(s => s.Id == id) ?? _skins[0];

    /// <summary>
    /// "Windows" skin: the midnight/pearl layout recoloured with the user's Windows accent, dark or
    /// light following the Windows app mode. Re-applied live when either changes.
    /// </summary>
    private static Skin BuildSystemSkin()
    {
        bool light = false;
        Color accent = C("#7C5CFF");
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            light = key?.GetValue("AppsUseLightTheme") is int v && v == 1;
            _uiSettings ??= CreateUiSettings();
            if (_uiSettings != null)
            {
                var c = _uiSettings.GetColorValue(light ? Windows.UI.ViewManagement.UIColorType.AccentDark1 : Windows.UI.ViewManagement.UIColorType.AccentLight1);
                accent = Color.FromRgb(c.R, c.G, c.B);
            }
        }
        catch { /* older Windows: defaults */ }
        var baseSkin = _skins.First(x => x.Id == (light ? "pearl" : "midnight"));
        var accent2 = RotateHue(accent, light ? -38 : 42);
        if (light) { accent = UnderWhite(accent); accent2 = UnderWhite(accent2); }
        return baseSkin with
        {
            Id = SystemSkinId,
            Name = L.T("ویندوز", "Windows"),
            Tagline = L.T("هماهنگ با حالت و رنگ ویندوز", "Follows your Windows colors"),
            Accent = accent,
            Accent2 = accent2,
            GlowA = light ? Mix(accent, Colors.White, 0.45) : Mix(accent, Colors.Black, 0.15),
            GlowB = light ? Mix(accent2, Colors.White, 0.5) : Mix(accent2, Colors.Black, 0.25),
        };
    }

    /// <summary>A light skin has white text on its accent; an accent too pale for that is made darker.</summary>
    private static Color UnderWhite(Color c)
    {
        for (int i = 0; i < 20 && Contrast(Colors.White, c) < TextContrast; i++) c = Mix(c, Colors.Black, 0.06);
        return c;
    }

    private static Windows.UI.ViewManagement.UISettings? CreateUiSettings()
    {
        try
        {
            var ui = new Windows.UI.ViewManagement.UISettings();
            ui.ColorValuesChanged += (_, _) => Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                if (Current.Id == SystemSkinId) Apply(SystemSkinId, SettingsService.Current.Translucent);
            });
            return ui;
        }
        catch { return null; }
    }

    private static Color RotateHue(Color c, double degrees)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        double h = 0, l = (max + min) / 2, d = max - min;
        double sat = d == 0 ? 0 : d / (1 - Math.Abs(2 * l - 1));
        if (d != 0)
        {
            if (max == r) h = 60 * (((g - b) / d) % 6);
            else if (max == g) h = 60 * ((b - r) / d + 2);
            else h = 60 * ((r - g) / d + 4);
        }
        h = ((h + degrees) % 360 + 360) % 360;
        sat = Math.Max(sat, 0.55); // keep the gradient lively even for greyish accents
        double cc = (1 - Math.Abs(2 * l - 1)) * sat, x = cc * (1 - Math.Abs(h / 60 % 2 - 1)), m = l - cc / 2;
        (double r1, double g1, double b1) = h switch
        {
            < 60 => (cc, x, 0.0), < 120 => (x, cc, 0.0), < 180 => (0.0, cc, x),
            < 240 => (0.0, x, cc), < 300 => (x, 0.0, cc), _ => (cc, 0.0, x),
        };
        byte B(double v) => (byte)Math.Clamp(Math.Round((v + m) * 255), 0, 255);
        return Color.FromRgb(B(r1), B(g1), B(b1));
    }

    public static void Apply(string? skinId, bool translucent)
    {
        WatchHighContrast();
        var s = Find(skinId);
        if (HighContrast) translucent = false;
        Current = s;
        var d = BuildDictionary(s, translucent);
        var merged = Application.Current.Resources.MergedDictionaries;
        if (_current != null) merged.Remove(_current);
        merged.Insert(0, d);
        _current = d;
        foreach (Window w in Application.Current.Windows) ApplyWindowFrame(w, translucent);
        SkinChanged?.Invoke();
    }

    // ------------------------------------------------------------ contrast

    /// <summary>Relative luminance (WCAG 2).</summary>
    internal static double Luminance(Color c)
    {
        static double Lin(byte v) { double x = v / 255.0; return x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
        return 0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B);
    }

    internal static double Contrast(Color a, Color b)
    {
        double x = Luminance(a), y = Luminance(b);
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    /// <summary>The smallest contrast body text may have on any surface it is drawn on (WCAG AA).</summary>
    internal const double TextContrast = 4.5;

    /// <summary>The colour itself, or the nearest step towards the skin's text colour that reads well on every one of the surfaces.</summary>
    private static Color Readable(Color c, Skin s, params Color[] surfaces)
    {
        for (int i = 0; i <= 20; i++)
        {
            var step = Mix(c, s.Text, i / 20.0);
            if (surfaces.All(b => Contrast(step, b) >= TextContrast + 0.05)) return step;
        }
        return s.Text;
    }

    /// <summary>Text on the accent gradient: white or near-black, whichever reads better at its weaker end.</summary>
    private static Color OnAccent(Skin s)
    {
        if (s.Id == "contrast") return SystemColors.HighlightTextColor;
        var ink = C("#070B16");
        double white = Math.Min(Contrast(Colors.White, s.Accent), Contrast(Colors.White, s.Accent2));
        return white >= Math.Min(Contrast(ink, s.Accent), Contrast(ink, s.Accent2)) ? Colors.White : ink;
    }

    internal static ResourceDictionary BuildDictionary(Skin s, bool translucent)
    {
        var d = new ResourceDictionary();
        void Col(string key, Color c)
        {
            d[key + "Color"] = c;
            var b = new SolidColorBrush(c);
            b.Freeze();
            d[key] = b;
        }

        bool contrast = s.Id == "contrast";
        byte shellAlpha = translucent ? (byte)(s.IsLight ? 0xB8 : 0x9E) : (byte)0xFF;
        Col("Bg0", WithAlpha(s.Bg0, shellAlpha));
        Col("Bg1", WithAlpha(s.Bg1, translucent ? (byte)0xC8 : (byte)0xFF));
        Col("Bg2", s.Bg2);
        Col("Bg3", s.Bg3);
        Col("Bg4", s.Bg4);
        // The page and the cards are panes of glass over the light behind them (see AmbientLight): enough of it comes
        // through to colour the room, not enough to touch the text on it.
        Col("Page", contrast ? s.Bg1 : WithAlpha(s.Bg1, translucent ? (byte)0xA8 : s.IsLight ? (byte)0xB4 : (byte)0xA6));
        Col("CardFill", contrast ? s.Bg2 : WithAlpha(s.Bg2, s.IsLight ? (byte)0xD9 : (byte)0xC4));
        Col("Glass", contrast ? s.Bg3 : s.IsLight ? C("#B8FFFFFF") : WithAlpha(Mix(s.Bg3, Colors.White, 0.06), 0xB0));
        Col("GlassHover", contrast ? s.Bg4 : s.IsLight ? C("#F2FFFFFF") : WithAlpha(Mix(s.Bg4, Colors.White, 0.08), 0xD8));
        Col("Stroke", s.Stroke);
        Col("StrokeStrong", Mix(s.Stroke, s.Text, 0.14));
        Col("Text", s.Text);
        Col("TextDim", Readable(s.TextDim, s, s.Bg1, s.Bg2, s.Bg3, s.Bg4));
        Col("TextFaint", Readable(s.TextFaint, s, s.Bg1, s.Bg2, s.Bg3));
        Col("Accent", s.Accent);
        Col("Accent2", s.Accent2);
        Col("Saffron", contrast ? s.Text : C(s.IsLight ? "#A35F00" : "#FFC15A"));   // ratings, and nothing else
        // the accents as text and icons: the same colour, moved towards the text colour where it would be hard to read
        Color[] inkOn = { s.Bg1, s.Bg2, s.Bg3, Mix(s.Bg2, s.Accent, 0x2A / 255.0) };
        Col("AccentInk", contrast ? s.Text : Readable(s.Accent, s, inkOn));
        Col("Accent2Ink", contrast ? s.Text : Readable(s.Accent2, s, inkOn));
        Col("AccentSoft", WithAlpha(s.Accent, 0x2A));
        Col("AccentSofter", WithAlpha(s.Accent, 0x16));
        Col("AccentText", OnAccent(s));
        Col("Danger", s.IsLight ? C("#E11D48") : C("#FF5C7A"));
        Col("Success", s.IsLight ? C("#059669") : C("#34D399"));
        Col("Warning", s.IsLight ? C("#D97706") : C("#FBBF24"));
        Col("CardHover", s.IsLight ? Mix(s.Bg2, s.Accent, 0.05) : Mix(s.Bg2, s.Text, 0.04));
        Col("Scrim", s.IsLight ? C("#66101218") : C("#99000000"));
        Col("GlowA", contrast ? Colors.Transparent : WithAlpha(s.GlowA, s.IsLight ? (byte)0x55 : (byte)0x40));
        Col("GlowB", contrast ? Colors.Transparent : WithAlpha(s.GlowB, s.IsLight ? (byte)0x44 : (byte)0x30));

        // Player overlays are always dark-on-video regardless of the skin.
        Col("OverlayPanel", C(contrast ? "#FF000000" : "#C20A0D15"));
        Col("OverlayPanelSolid", C("#F20B0D13"));
        Col("OverlayStroke", C("#24FFFFFF"));
        Col("OverlayText", C("#FFFFFFFF"));
        Col("OverlayTextDim", C("#B8FFFFFF"));
        Col("OverlayHover", C("#26FFFFFF"));
        Col("OverlayPressed", C("#40FFFFFF"));

        d["AccentGradient"] = Frozen(new LinearGradientBrush(s.Accent, s.Accent2, new Point(0, 0), new Point(1, 1)));
        d["AccentGradientH"] = Frozen(new LinearGradientBrush(s.Accent, s.Accent2, new Point(0, 0.5), new Point(1, 0.5)));
        d["AccentGradientSoft"] = Frozen(new LinearGradientBrush(WithAlpha(s.Accent, 0x40), WithAlpha(s.Accent2, 0x30), new Point(0, 0), new Point(1, 1)));

        // the light catches the upper edge of a pane: a border that is brighter at the top
        LinearGradientBrush Edge(Color top, Color bottom) => new(top, bottom, new Point(0, 0), new Point(0, 1));
        d["Edge"] = Frozen(Edge(contrast ? s.Text : s.IsLight ? s.Stroke : WithAlpha(Mix(s.Stroke, s.Text, 0.30), 0xC0), contrast ? s.Text : s.Stroke));
        d["OverlayEdge"] = Frozen(Edge(C(contrast ? "#FFFFFFFF" : "#4DFFFFFF"), C(contrast ? "#FFFFFFFF" : "#17FFFFFF")));
        d["OverlayGlass"] = Frozen(contrast ? new SolidColorBrush(Colors.Black) : Edge(C("#C71A2030"), C("#DB080A11")));

        var shade = new LinearGradientBrush { StartPoint = new Point(0.5, 0), EndPoint = new Point(0.5, 1) };
        shade.GradientStops.Add(new GradientStop(C("#00000000"), 0));
        shade.GradientStops.Add(new GradientStop(C("#59000000"), 0.45));
        shade.GradientStops.Add(new GradientStop(C("#D9000000"), 1));
        d["BottomShade"] = Frozen(shade);
        var top = new LinearGradientBrush { StartPoint = new Point(0.5, 0), EndPoint = new Point(0.5, 1) };
        top.GradientStops.Add(new GradientStop(C("#B3000000"), 0));
        top.GradientStops.Add(new GradientStop(C("#00000000"), 1));
        d["TopShade"] = Frozen(top);

        d["Radius"] = new CornerRadius(s.Radius);
        d["RadiusSmall"] = new CornerRadius(Math.Max(4, s.Radius - 6));
        d["RadiusLarge"] = new CornerRadius(s.Radius + 6);
        d["FloatingBar"] = s.FloatingBar;
        d["IsLightSkin"] = s.IsLight;
        return d;
    }

    private static Brush Frozen(Brush b) { b.Freeze(); return b; }

    /// <summary>Dark title bar / Mica backdrop (Windows 11) for a window.</summary>
    public static void ApplyWindowFrame(Window w, bool translucent)
    {
        var hwnd = new WindowInteropHelper(w).Handle;
        if (hwnd == IntPtr.Zero) return;
        if (HighContrast) translucent = false;
        int dark = Current.IsLight ? 0 : 1;
        Win32.DwmSetWindowAttribute(hwnd, Win32.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
        int corner = 2; // DWMWCP_ROUND
        Win32.DwmSetWindowAttribute(hwnd, Win32.DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));
        if (w is MainWindow)
        {
            int backdrop = translucent ? 2 /* Mica */ : 1 /* none */;
            Win32.DwmSetWindowAttribute(hwnd, Win32.DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, sizeof(int));
            var src = HwndSource.FromHwnd(hwnd);
            if (src?.CompositionTarget != null)
                src.CompositionTarget.BackgroundColor = translucent ? Colors.Transparent : Current.Bg0;
        }
    }
}
