using System.Windows;
using System.Windows.Controls;

namespace NavaPlayer.Controls;

/// <summary>Nava's own mark. Up to 32 px it has one ring less, so that the rings stay apart.</summary>
public partial class LogoMark : UserControl
{
    public LogoMark()
    {
        InitializeComponent();
        SizeChanged += (_, e) =>
        {
            bool small = e.NewSize.Width <= 32;
            Small.Visibility = small ? Visibility.Visible : Visibility.Collapsed;
            Full.Visibility = small ? Visibility.Collapsed : Visibility.Visible;
        };
    }
}
