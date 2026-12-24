using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NavaPlayer.Services;

namespace NavaPlayer.Controls;

/// <summary>What the guide grid's rows need from their page.</summary>
public interface IGuideContext
{
    DateTime WindowStart { get; }
    double WindowMinutes { get; }
    List<EpgProgramme> Programmes(IptvChannel c, DateTime from, DateTime to);
    bool IsReminded(IptvChannel c, EpgProgramme p);
    bool CanReplay(IptvChannel c, EpgProgramme p);
    /// <summary>A click: the live programme plays, a recorded one replays, a later one gets a reminder (null: no guide).</summary>
    void Activate(IptvChannel c, EpgProgramme? p);
}

/// <summary>
/// One channel's programmes on the guide grid, drawn directly so a list of thousands of channels stays
/// fast: rounded blocks, the programme on now with the part already shown, a "now" line, reminder bells
/// and recording marks. Time runs the way the interface reads: from right to left in Persian, from left to right in English.
/// </summary>
public sealed class GuideRowView : FrameworkElement
{
    /// <summary>The page the rows belong to (there is one guide).</summary>
    public static IGuideContext? Context { get; set; }

    public static readonly DependencyProperty ChannelProperty = DependencyProperty.Register(nameof(Channel), typeof(IptvChannel), typeof(GuideRowView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((GuideRowView)d)._hover = null));

    public IptvChannel? Channel
    {
        get => (IptvChannel?)GetValue(ChannelProperty);
        set => SetValue(ChannelProperty, value);
    }

    private List<EpgProgramme> _shown = new();
    private EpgProgramme? _hover;
    private bool _hoverEmpty;
    private static readonly Typeface Ui = new(new FontFamily(new Uri("pack://application:,,,/"), "./Assets/Fonts/#Vazirmatn"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    public GuideRowView()
    {
        FlowDirection = FlowDirection.LeftToRight; // laid out by hand, in the reading direction
        Cursor = Cursors.Hand;
        ToolTipService.SetInitialShowDelay(this, 400);
        ToolTipService.SetPlacement(this, System.Windows.Controls.Primitives.PlacementMode.Mouse);
    }

    internal static double X(double width, DateTime t, DateTime start, double pxPerMin) =>
        L.En ? (t - start).TotalMinutes * pxPerMin : width - (t - start).TotalMinutes * pxPerMin;

    private Brush Res(string key, Brush fallback) => TryFindResource(key) as Brush ?? fallback;

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h)); // the whole row takes clicks
        var ctx = Context;
        var ch = Channel;
        if (ctx == null || ch == null || w < 20 || h < 10) return;
        var start = ctx.WindowStart;
        var end = start.AddMinutes(ctx.WindowMinutes);
        double ppm = w / ctx.WindowMinutes;
        var now = DateTime.Now;
        double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        var bg3 = Res("Bg3", Brushes.DimGray);
        var text = Res("Text", Brushes.White);
        var dim = Res("TextDim", Brushes.Gray);
        var faint = Res("TextFaint", Brushes.Gray);
        var accent = Res("Accent", Brushes.MediumPurple);
        var soft = Res("AccentSoft", Brushes.SlateBlue);
        var hoverFill = new SolidColorBrush(Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF));
        var pastFill = new SolidColorBrush(Color.FromArgb(0x10, 0xFF, 0xFF, 0xFF));
        var elapsed = new SolidColorBrush(accent is SolidColorBrush ab ? Color.FromArgb(0x44, ab.Color.R, ab.Color.G, ab.Color.B) : Color.FromArgb(0x44, 0x80, 0x60, 0xFF));
        var remindPen = new Pen(accent, 1.4);

        _shown = ctx.Programmes(ch, start, end);
        if (_shown.Count == 0)
        {
            var r0 = new Rect(2, 4, w - 4, h - 8);
            dc.DrawRoundedRectangle(_hoverEmpty ? hoverFill : pastFill, null, r0, 9, 9);
            var t0 = Ft(L.T("راهنمای برنامه برای این شبکه نیست — برای تماشا کلیک کنید", "No program guide for this channel — click to watch"), 12, FontWeights.Normal, faint, r0.Width - 20, dip);
            dc.DrawText(t0, new Point(r0.Left + 10, r0.Top + (r0.Height - t0.Height) / 2));
            return;
        }

        var blocks = new List<(EpgProgramme P, Rect Rect, bool Live, bool Past, bool Replay, bool Remind)>();
        foreach (var p in _shown)
        {
            double xs = X(w, p.Start, start, ppm), xe = X(w, p.Stop, start, ppm), xl = Math.Max(0, Math.Min(xs, xe)), xr = Math.Min(w, Math.Max(xs, xe));
            var rect = new Rect(xl + 1.5, 4, Math.Max(0, xr - xl - 3), h - 8);
            if (rect.Width < 3) continue;
            bool live = p.Start <= now && p.Stop > now, past = p.Stop <= now;
            bool replay = past && ctx.CanReplay(ch, p);
            bool remind = !past && !live && ctx.IsReminded(ch, p);
            blocks.Add((p, rect, live, past, replay, remind));
            dc.DrawRoundedRectangle(live ? soft : past ? pastFill : bg3, remind ? remindPen : null, rect, 9, 9);
            if (live)
            {
                // the part already on air, from the start to now
                double xn = X(w, now, start, ppm);
                dc.PushClip(new RectangleGeometry(rect, 9, 9));
                double from = L.En ? rect.Left : Math.Max(rect.Left, xn), to = L.En ? Math.Min(rect.Right, xn) : rect.Right;
                dc.DrawRectangle(elapsed, null, new Rect(from, rect.Top, Math.Max(0, to - from), rect.Height));
                dc.Pop();
            }
            if (p == _hover) dc.DrawRoundedRectangle(hoverFill, null, rect, 9, 9);
        }

        if (now > start && now < end)
        {
            double xn = X(w, now, start, ppm);
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(0xC0, 0xFF, 0x4D, 0x6A)), null, new Rect(xn - 1, 0, 2, h));
        }

        foreach (var (p, rect, live, past, replay, remind) in blocks)
        {
            if (rect.Width < 24) continue;

            dc.PushClip(new RectangleGeometry(rect));
            double iconRoom = replay || remind ? 18 : 0, tx = rect.Left + 8 + (L.En ? 0 : iconRoom); // the mark stands at the far end
            var title = Ft(p.Title, 12.5, live ? FontWeights.Bold : FontWeights.SemiBold, past && !replay ? dim : text, Math.Max(4, rect.Width - 16 - iconRoom), dip);
            dc.DrawText(title, new Point(tx, rect.Top + 7));
            string sub = Fa.Digits(p.Start.ToString("HH:mm"));
            if (live) sub += L.Sep + Fa.Digits(((int)Math.Ceiling((p.Stop - now).TotalMinutes)).ToString()) + L.T(" دقیقه مانده", " min left");
            else if (replay) sub += L.T("، آرشیو", " · catch-up");
            var subText = Ft(sub, 10.5, FontWeights.Normal, live ? accent : faint, Math.Max(4, rect.Width - 16 - iconRoom), dip);
            dc.DrawText(subText, new Point(tx, rect.Top + 7 + title.Height + 1));
            if (iconRoom > 0)
            {
                var icon = new FormattedText(replay ? "\uE768" : "\uEA8F", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Icons, 12, replay ? text : accent, dip);
                dc.DrawText(icon, new Point(L.En ? rect.Right - 7 - icon.Width : rect.Left + 7, rect.Top + (rect.Height - icon.Height) / 2));
            }
            dc.Pop();
        }
    }

    /// <summary>One line on the interface's start edge, in the direction of its first strong letter
    /// (as <see cref="Bidi"/> does for TextBlocks); no digit substitution, which reorders "IRIB 1".</summary>
    private static FormattedText Ft(string s, double size, FontWeight weight, Brush brush, double maxWidth, double dip)
    {
        bool rtl = MainWindow.StartsRtl(s);
        return new FormattedText(s, CultureInfo.InvariantCulture, rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
            new Typeface(Ui.FontFamily, FontStyles.Normal, weight, FontStretches.Normal), size, brush, dip)
        {
            MaxTextWidth = Math.Max(1, maxWidth),
            MaxLineCount = 1,
            Trimming = TextTrimming.CharacterEllipsis,
            TextAlignment = Bidi.StartEdge(rtl),
        };
    }

    private EpgProgramme? At(double x)
    {
        var ctx = Context;
        if (ctx == null || ActualWidth <= 0) return null;
        double ppm = ActualWidth / ctx.WindowMinutes;
        var t = ctx.WindowStart.AddMinutes((L.En ? x : ActualWidth - x) / ppm);
        return _shown.FirstOrDefault(p => p.Start <= t && p.Stop > t);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var p = At(e.GetPosition(this).X);
        bool empty = _shown.Count == 0;
        if (p == _hover && empty == _hoverEmpty) return;
        _hover = p;
        _hoverEmpty = empty;
        ToolTip = p == null ? null : Tip(p);
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = null;
        _hoverEmpty = false;
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (Channel is { } ch) Context?.Activate(ch, At(e.GetPosition(this).X));
        e.Handled = true;
    }

    private string Tip(EpgProgramme p)
    {
        var now = DateTime.Now;
        var when = Fa.Digits(p.Start.ToString("HH:mm")) + L.T(" تا ", " to ") + Fa.Digits(p.Stop.ToString("HH:mm"));
        string action = p.Start <= now && p.Stop > now ? L.T("کلیک: تماشا", "Click: watch")
            : p.Stop <= now ? (Channel != null && Context?.CanReplay(Channel, p) == true ? L.T("کلیک: پخش از آرشیو", "Click: play from catch-up") : L.T("پخش شده", "Aired"))
            : Channel != null && Context?.IsReminded(Channel, p) == true ? L.T("کلیک: لغو یادآوری", "Click: cancel reminder") : L.T("کلیک: یادآوری هنگام شروع", "Click: remind me when it starts");
        var desc = string.IsNullOrWhiteSpace(p.Description) ? "" : "\n" + (p.Description!.Length > 220 ? p.Description[..220] + "…" : p.Description);
        return p.Title + "\n" + when + desc + "\n" + action;
    }
}

/// <summary>The time line above the guide grid: half-hour marks and the current time, on the rows' scale.</summary>
public sealed class GuideRuler : FrameworkElement
{
    private static readonly Typeface Ui = new(new FontFamily(new Uri("pack://application:,,,/"), "./Assets/Fonts/#Vazirmatn"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    public GuideRuler() => FlowDirection = FlowDirection.LeftToRight;

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        var ctx = GuideRowView.Context;
        if (ctx == null || w < 20) return;
        double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var start = ctx.WindowStart;
        var end = start.AddMinutes(ctx.WindowMinutes);
        double ppm = w / ctx.WindowMinutes;
        var faint = TryFindResource("TextFaint") as Brush ?? Brushes.Gray;
        var text = TryFindResource("Text") as Brush ?? Brushes.White;
        var stroke = TryFindResource("Stroke") as Brush ?? Brushes.DimGray;
        var t = new DateTime(start.Year, start.Month, start.Day, start.Hour, start.Minute >= 30 ? 30 : 0, 0);
        if (t < start) t = t.AddMinutes(30);
        for (; t <= end; t = t.AddMinutes(30))
        {
            double x = GuideRowView.X(w, t, start, ppm);
            bool hour = t.Minute == 0;
            dc.DrawRectangle(stroke, null, new Rect(x - 0.5, h - (hour ? 9 : 5), 1, hour ? 9 : 5));
            var label = new FormattedText(Fa.Digits(t.ToString("HH:mm")), CultureInfo.GetCultureInfo("fa-IR"), FlowDirection.LeftToRight, Ui, hour ? 12 : 11, hour ? text : faint, dip);
            double lx = Math.Clamp(x - label.Width / 2, 0, w - label.Width);
            dc.DrawText(label, new Point(lx, h - 12 - label.Height));
        }
        var now = DateTime.Now;
        if (now > start && now < end)
        {
            double x = GuideRowView.X(w, now, start, ppm);
            var red = new SolidColorBrush(Color.FromRgb(0xFF, 0x4D, 0x6A));
            var label = new FormattedText(L.T("اکنون ", "Now ") + Fa.Digits(now.ToString("HH:mm")), L.Culture, L.Flow, Ui, 11, Brushes.White, dip);
            var pill = new Rect(Math.Clamp(x - label.Width / 2 - 8, 0, w - label.Width - 16), 0, label.Width + 16, label.Height + 4);
            dc.DrawRoundedRectangle(red, null, pill, 8, 8);
            dc.DrawText(label, new Point(pill.Left + 8 + (L.En ? 0 : label.Width), pill.Top + 2)); // right-to-left text is drawn from its right edge
            dc.DrawRectangle(red, null, new Rect(x - 1, pill.Bottom, 2, h - pill.Bottom));
        }
    }
}
