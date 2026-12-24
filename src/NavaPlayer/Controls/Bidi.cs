using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;

namespace NavaPlayer.Controls;

/// <summary>
/// Titles can be Persian or Latin. In the RTL UI a Latin title in an RTL paragraph gets its
/// punctuation reordered ("...Title |"). <c>Bidi.Auto="Right"</c> gives a TextBlock the direction
/// of its first strong character while keeping it on the interface's start edge (right in the Persian UI,
/// left in the English one), like the rest of the UI;
/// <c>"Keep"</c> only fixes the direction (for centred text).
/// </summary>
public static class Bidi
{
    public static readonly DependencyProperty AutoProperty = DependencyProperty.RegisterAttached(
        "Auto", typeof(string), typeof(Bidi), new PropertyMetadata(null, OnAutoChanged));

    public static string? GetAuto(DependencyObject d) => (string?)d.GetValue(AutoProperty);
    public static void SetAuto(DependencyObject d, string? value) => d.SetValue(AutoProperty, value);

    private static readonly DependencyPropertyDescriptor TextDescriptor =
        DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock));

    private static void OnAutoChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock tb) return;
        tb.Loaded -= OnLoaded;
        tb.Unloaded -= OnUnloaded;
        TextDescriptor.RemoveValueChanged(tb, OnTextChanged);
        if (e.NewValue == null) return;
        // The descriptor holds a strong reference, so only listen while the element is in the tree.
        tb.Loaded += OnLoaded;
        tb.Unloaded += OnUnloaded;
        if (tb.IsLoaded) TextDescriptor.AddValueChanged(tb, OnTextChanged);
        Apply(tb);
    }

    private static void OnLoaded(object sender, RoutedEventArgs e)
    {
        var tb = (TextBlock)sender;
        TextDescriptor.RemoveValueChanged(tb, OnTextChanged);
        TextDescriptor.AddValueChanged(tb, OnTextChanged);
        Apply(tb);
    }

    private static void OnUnloaded(object sender, RoutedEventArgs e) =>
        TextDescriptor.RemoveValueChanged((TextBlock)sender, OnTextChanged);

    private static void OnTextChanged(object? sender, EventArgs e)
    {
        if (sender is TextBlock tb) Apply(tb);
    }

    private static void Apply(TextBlock tb)
    {
        bool rtl = MainWindow.StartsRtl(tb.Text ?? "");
        tb.FlowDirection = rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        if (GetAuto(tb) == "Right")
        {
            tb.TextAlignment = StartEdge(rtl);
        }
    }

    /// <summary>Keeps a text of either direction on the interface's start edge (right in Persian, left in English).
    /// TextAlignment is relative to the flow: Left = leading edge.</summary>
    public static TextAlignment StartEdge(bool rtl) => rtl == !NavaPlayer.Services.L.En ? TextAlignment.Left : TextAlignment.Right;

}
