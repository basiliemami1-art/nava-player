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
        new("midnight", L.T("نیمه‌شب", "Midnight"), L.T("بنفش و فیروزه‌ای روی سرمه‌ای عمیق", "Violet and teal on deep navy"), false,
            C("#08090E"), C("#0E1017"), C("#151822"), C("#1D2130"), C("#262B3D"),
            C("#232838"), C("#F3F5FA"), C("#A4AABC"), C("#6A7188"),
            C("#7C5CFF"), C("#22D3EE"), C("#6D4DFF"), C("#0EA5C6")),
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
            C("#6D5DFC"), C("#EC4899"), C("#A5B4FC"), C("#F9A8D4")),
        new("sakura", L.T("شکوفه", "Blossom"), L.T("روشن با صورتی ملایم", "Light with a soft pink"), true,
            C("#FBF5F7"), C("#FFFFFF"), C("#FFFFFF"), C("#F6E9EE"), C("#EFDCE4"),
            C("#EFDFE6"), C("#1F1519"), C("#6E5560"), C("#9C8490"),
            C("#E11D74"), C("#F97316"), C("#FBCFE8"), C("#FED7AA")),
    };

    private static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    private static Color WithAlpha(Color c, byte a) => Color.FromArgb(a, c.R, c.G, c.B);

    private static Color Mix(Color a, Color b, double t) => Color.FromArgb(
        (byte)(a.A + (b.A - a.A) * t), (byte)(a.R + (b.R - a.R) * t),
        (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    public static Skin Find(string? id) =>
        id == SystemSkinId ? BuildSystemSkin() : _skins.FirstOrDefault(s => s.Id == id) ?? _skins[0];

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
        return baseSkin with
        {
            Id = SystemSkinId,
            Name = L.T("ویندوز", "Windows"),
            Tagline = L.T("هماهنگ با حالت روشن/تیره و رنگ ویندوز", "Follows Windows' light/dark mode and accent color"),
            Accent = accent,
            Accent2 = accent2,
            GlowA = light ? Mix(accent, Colors.White, 0.45) : Mix(accent, Colors.Black, 0.15),
            GlowB = light ? Mix(accent2, Colors.White, 0.5) : Mix(accent2, Colors.Black, 0.25),
        };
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
        var s = Find(skinId);
        Current = s;
        var d = BuildDictionary(s, translucent);
        var merged = Application.Current.Resources.MergedDictionaries;
        if (_current != null) merged.Remove(_current);
        merged.Insert(0, d);
        _current = d;
        foreach (Window w in Application.Current.Windows) ApplyWindowFrame(w, translucent);
        SkinChanged?.Invoke();
    }

    private static ResourceDictionary BuildDictionary(Skin s, bool translucent)
    {
        var d = new ResourceDictionary();
        void Col(string key, Color c)
        {
            d[key + "Color"] = c;
            var b = new SolidColorBrush(c);
            b.Freeze();
            d[key] = b;
        }

        byte shellAlpha = translucent ? (byte)(s.IsLight ? 0xB8 : 0x9E) : (byte)0xFF;
        Col("Bg0", WithAlpha(s.Bg0, shellAlpha));
        Col("Bg1", WithAlpha(s.Bg1, translucent ? (byte)0xC8 : (byte)0xFF));
        Col("Bg2", s.Bg2);
        Col("Bg3", s.Bg3);
        Col("Bg4", s.Bg4);
        Col("Stroke", s.Stroke);
        Col("StrokeStrong", Mix(s.Stroke, s.Text, 0.14));
        Col("Text", s.Text);
        Col("TextDim", s.TextDim);
        Col("TextFaint", s.TextFaint);
        Col("Accent", s.Accent);
        Col("Accent2", s.Accent2);
        Col("AccentSoft", WithAlpha(s.Accent, 0x2A));
        Col("AccentSofter", WithAlpha(s.Accent, 0x16));
        Col("AccentText", IsBright(s.Accent) ? C("#111317") : Colors.White);
        Col("Danger", s.IsLight ? C("#E11D48") : C("#FF5C7A"));
        Col("Success", s.IsLight ? C("#059669") : C("#34D399"));
        Col("Warning", s.IsLight ? C("#D97706") : C("#FBBF24"));
        Col("CardHover", s.IsLight ? Mix(s.Bg2, s.Accent, 0.05) : Mix(s.Bg2, s.Text, 0.04));
        Col("Scrim", s.IsLight ? C("#66101218") : C("#99000000"));
        Col("GlowA", WithAlpha(s.GlowA, s.IsLight ? (byte)0x55 : (byte)0x40));
        Col("GlowB", WithAlpha(s.GlowB, s.IsLight ? (byte)0x44 : (byte)0x30));

        // Player overlays are always dark-on-video regardless of the skin.
        Col("OverlayPanel", C("#B80B0D13"));
        Col("OverlayPanelSolid", C("#F20B0D13"));
        Col("OverlayStroke", C("#24FFFFFF"));
        Col("OverlayText", C("#FFFFFFFF"));
        Col("OverlayTextDim", C("#B8FFFFFF"));
        Col("OverlayHover", C("#26FFFFFF"));
        Col("OverlayPressed", C("#40FFFFFF"));

        d["AccentGradient"] = Frozen(new LinearGradientBrush(s.Accent, s.Accent2, new Point(0, 0), new Point(1, 1)));
        d["AccentGradientH"] = Frozen(new LinearGradientBrush(s.Accent, s.Accent2, new Point(0, 0.5), new Point(1, 0.5)));
        d["AccentGradientSoft"] = Frozen(new LinearGradientBrush(WithAlpha(s.Accent, 0x40), WithAlpha(s.Accent2, 0x30), new Point(0, 0), new Point(1, 1)));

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

    private static bool IsBright(Color c) => (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) > 170;

    /// <summary>Dark title bar / Mica backdrop (Windows 11) for a window.</summary>
    public static void ApplyWindowFrame(Window w, bool translucent)
    {
        var hwnd = new WindowInteropHelper(w).Handle;
        if (hwnd == IntPtr.Zero) return;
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
