using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;

namespace NavaPlayer.Controls;

/// <summary>
/// Gives every button a name screen readers can say. Icon-only buttons show a Segoe Fluent glyph (a private-use
/// character), which Narrator and NVDA read as nothing or "unknown"; their tooltip already says what they do.
/// A name set in XAML or code always wins.
/// </summary>
internal static class AccessibleNames
{
    private static readonly IValueConverter ToolTipText = new TipConverter();
    private static readonly RoutedEventHandler OnLoaded = (s, _) => Apply((ButtonBase)s);

    /// <summary>Set when the name was worked out here (not by the page), so it can be worked out again.</summary>
    private static readonly DependencyProperty AutoProperty =
        DependencyProperty.RegisterAttached("Auto", typeof(bool), typeof(AccessibleNames), new PropertyMetadata(false));

    /// <remarks>
    /// WPF only raises Loaded on elements that have an instance handler, so a class handler would miss most
    /// buttons. Instead, whenever a button gets content or a tooltip, it gets a (single) Loaded handler.
    /// </remarks>
    public static void Register()
    {
        foreach (var property in new[] { ContentControl.ContentProperty, FrameworkElement.ToolTipProperty })
        {
            try { property.OverrideMetadata(typeof(ButtonBase), new FrameworkPropertyMetadata(Watch)); }
            catch (ArgumentException ex) { Services.Log.Warn("accessible names: " + ex.Message); }
        }
    }

    private static void Watch(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ButtonBase button) return;
        button.Loaded -= OnLoaded;
        button.Loaded += OnLoaded;
        if (button.IsLoaded && e.Property == ContentControl.ContentProperty) Apply(button);
    }

    internal static void Apply(ButtonBase button)
    {
        bool auto = (bool)button.GetValue(AutoProperty);
        if (!auto && (button.ReadLocalValue(AutomationProperties.NameProperty) is string { Length: > 0 }
                      || BindingOperations.IsDataBound(button, AutomationProperties.NameProperty))) return;

        string? name = button.Content switch
        {
            string text when Readable(text) is { Length: > 0 } readable => readable != text.Trim() ? readable : null, // null: the text itself is the name
            UIElement element when FirstText(element) is { Length: > 0 } inner => inner,
            _ => "",
        };
        if (name == null)
        {
            if (auto) { button.ClearValue(AutomationProperties.NameProperty); button.ClearValue(AutoProperty); }
            return;
        }
        if (name.Length > 0)
        {
            BindingOperations.ClearBinding(button, AutomationProperties.NameProperty);
            AutomationProperties.SetName(button, name);
        }
        else if (!BindingOperations.IsDataBound(button, AutomationProperties.NameProperty))
        {
            // Follows the tooltip, so buttons whose tooltip changes (play/pause, mute) stay correct.
            BindingOperations.SetBinding(button, AutomationProperties.NameProperty,
                new Binding(nameof(FrameworkElement.ToolTip)) { RelativeSource = RelativeSource.Self, Converter = ToolTipText, Mode = BindingMode.OneWay });
        }
        button.SetValue(AutoProperty, true);
    }

    /// <summary>The text without icon-font glyphs (Unicode private use area) and control characters.</summary>
    internal static string Readable(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var chars = text.Where(c => c is < '\uE000' or > '\uF8FF' && !char.IsControl(c)).ToArray();
        var clean = new string(chars).Trim();
        return clean.Any(char.IsLetterOrDigit) ? clean : "";
    }

    private static string FirstText(DependencyObject root)
    {
        if (Readable(AutomationProperties.GetName(root)) is { Length: > 0 } named) return named;
        if (root is TextBlock tb && Readable(tb.Text) is { Length: > 0 } t) return t;
        if (root is AccessText at && Readable(at.Text) is { Length: > 0 } a) return a;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            if (FirstText(child) is { Length: > 0 } found) return found;
        return "";
    }

    private sealed class TipConverter : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
        {
            string s => Readable(s),
            ToolTip { Content: string s } => Readable(s),
            ToolTip { Content: DependencyObject d } => FirstText(d),
            DependencyObject d => FirstText(d),
            _ => "",
        };

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
    }
}
