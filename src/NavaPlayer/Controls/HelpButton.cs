using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace NavaPlayer.Controls;

public sealed class HelpButton : Button
{
    private static HelpButton? _active;
    private readonly ToolTip _tip = new() { Placement = PlacementMode.Bottom, StaysOpen = true };
    private Window? _host;
    internal ToolTip Tip => _tip;
    public string Heading { get; set; } = "";
    public string Explanation { get; set; } = "";
    internal bool Showing => _tip.IsOpen;
    internal static HelpButton? Active => _active;

    public HelpButton()
    {
        SetResourceReference(StyleProperty, "HelpCircle");
        Loaded += (_, _) =>
        {
            AutomationProperties.SetName(this, L.T("راهنمای ", "Help for ") + Heading);
            AutomationProperties.SetHelpText(this, Explanation);
        };
        IsVisibleChanged += (_, _) => { if (!IsVisible) Dismiss(); };
        Unloaded += (_, _) => Dismiss();
        MouseEnter += (_, _) => ShowHelp();
        MouseLeave += (_, _) => { if (!IsKeyboardFocused) Dismiss(); };
        GotKeyboardFocus += (_, _) => { BringIntoView(); ShowHelp(); };
        LostKeyboardFocus += (_, _) => Dismiss();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && Showing) { Dismiss(); e.Handled = true; }
        };
        Click += (_, _) => ShowHelp();
    }

    internal void ShowHelp()
    {
        if (!IsVisible || Showing) return;
        _active?.Dismiss();
        _active = this;
        var body = new StackPanel { MaxWidth = 302, Margin = new Thickness(5, 6, 5, 7), FlowDirection = FlowDirection };
        body.Children.Add(new TextBlock { Text = Heading, FontSize = 14, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap });
        body.Children.Add(new TextBlock { Text = Explanation, FontSize = 13, LineHeight = 23,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 0) });
        _tip.Content = body;
        _tip.PlacementTarget = this;
        _tip.FlowDirection = FlowDirection;
        _tip.IsOpen = true;
        Background = (Brush)FindResource("Accent");
        Foreground = (Brush)FindResource("AccentText");
        _host = Window.GetWindow(this);
        if (_host != null) _host.Deactivated += OnDeactivate;
    }

    private void OnDeactivate(object? sender, EventArgs e) => Dismiss();

    internal void Dismiss()
    {
        if (_active != this) return;
        _active = null;
        _tip.IsOpen = false;
        ClearValue(BackgroundProperty);
        ClearValue(ForegroundProperty);
        if (_host != null) _host.Deactivated -= OnDeactivate;
        _host = null;
    }
}
