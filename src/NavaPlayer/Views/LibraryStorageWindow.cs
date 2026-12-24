using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using NavaPlayer.Library;
using NavaPlayer.Services;

namespace NavaPlayer.Views;

public sealed class LibraryStorageWindow : Window
{
    private readonly ListBox _folders = new() { MinHeight = 110, MaxHeight = 180 };
    private readonly TextBox _limit = new(), _days = new(), _memory = new();
    private readonly CheckBox _disk = new() { Content = L.T("ذخیرهٔ بافر شبکه روی دیسک (با کنترل فضای آزاد)", "Keep the network buffer on disk (with free-space control)") };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 10) };
    private readonly TextBlock _location = new() { TextWrapping = TextWrapping.Wrap, FlowDirection = FlowDirection.LeftToRight };
    private string _newFolder;
    public LibraryStorageWindow(Window owner)
    {
        Owner = owner; Title = L.T("پوشه‌ها و حافظهٔ موقت", "Folders and temporary storage"); Width = 570; Height = 660; MinWidth = 390; MinHeight = 450;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; FlowDirection = L.Flow;
        SetResourceReference(BackgroundProperty, "Bg1"); SetResourceReference(ForegroundProperty, "Text"); SetResourceReference(FontFamilyProperty, "UiFont");
        var panel = new StackPanel { Margin = new Thickness(24) }; Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        panel.Children.Add(new TextBlock { Text = L.T("پوشه‌های کتابخانه", "Library folders"), FontSize = 20, FontWeight = FontWeights.Bold });
        _folders.SetResourceReference(StyleProperty, "PlainListBox"); _folders.SetResourceReference(ItemsControl.ItemContainerStyleProperty, "TextListItem");
        // a long path wraps: cut short, it would lose the very folder that tells it apart
        var path = new FrameworkElementFactory(typeof(TextBlock)); path.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding());
        path.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap); path.SetValue(FlowDirectionProperty, FlowDirection.LeftToRight);
        _folders.ItemTemplate = new DataTemplate { VisualTree = path };
        var frame = new Border { Child = _folders, Padding = new Thickness(6), Margin = new Thickness(0, 10, 0, 0), BorderThickness = new Thickness(1) };
        frame.SetResourceReference(Border.BackgroundProperty, "CardFill"); frame.SetResourceReference(Border.BorderBrushProperty, "Edge"); frame.SetResourceReference(Border.CornerRadiusProperty, "Radius");
        panel.Children.Add(frame); RefreshFolders();
        var folderButtons = new WrapPanel { Margin = new Thickness(0, 8, 0, 12) }; panel.Children.Add(folderButtons);
        Button Add(string label, Action action) { var button = new Button { Content = label, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(10, 7, 10, 7) }; button.SetResourceReference(StyleProperty, "SecondaryButton"); button.Click += (_, _) => action(); return button; }
        folderButtons.Children.Add(Add(L.T("افزودن…", "Add…"), () => { var dlg = new OpenFolderDialog(); if (dlg.ShowDialog(this) == true) { MediaCatalog.AddFolder(dlg.FolderName); RefreshFolders(); } }));
        folderButtons.Children.Add(Add(L.T("حذف از کتابخانه", "Remove from library"), () => { if (_folders.SelectedItem is string folder) { MediaCatalog.RemoveFolder(folder); RefreshFolders(); } }));
        panel.Children.Add(new TextBlock { Text = L.T("حذف پوشه از این فهرست، فایل‌های شما را حذف نمی‌کند.", "Removing a folder from this list doesn't delete your files."), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 16) });
        void Field(string label, TextBox box, int value) { panel.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 8, 0, 4) }); box.Text = value.ToString(); box.FlowDirection = FlowDirection.LeftToRight; panel.Children.Add(box); }
        var s = SettingsService.Current;
        Field(L.T("سقف کش تولیدشده (۱۲۸ تا ۳۲۷۶۸ مگابایت)", "Generated cache limit (128 to 32768 MB)"), _limit, s.CacheLimitMb);
        Field(L.T("پاک‌سازی کش قدیمی‌تر از چند روز (۱ تا ۳۶۵)", "Clear cache older than this many days (1 to 365)"), _days, s.CacheRetentionDays);
        Field(L.T("بافر حافظهٔ شبکه (۳۲ تا ۵۱۲ مگابایت)", "Network memory buffer (32 to 512 MB)"), _memory, s.StreamMemoryMb);
        _disk.SetResourceReference(StyleProperty, "Switch"); _disk.IsChecked = s.StreamDiskCache; _disk.Margin = new Thickness(0, 14, 0, 12); panel.Children.Add(_disk);
        _newFolder = s.CacheFolder; _location.Text = AppPaths.CacheDir; panel.Children.Add(_location);
        panel.Children.Add(Add(L.T("انتخاب محل کش…", "Choose the cache location…"), () => { var dlg = new OpenFolderDialog(); if (dlg.ShowDialog(this) == true) { _newFolder = dlg.FolderName; _location.Text = Path.Combine(_newFolder, "NavaPlayer-cache") + L.T("\nپس از اجرای دوباره اعمال می‌شود.", "\nApplies after a restart."); } }));
        panel.Children.Add(Add(L.T("پاک‌سازی امن کش", "Safely clear the cache"), async () => { _status.Text = L.T("در حال پاک‌سازی…", "Clearing…"); long freed = await CacheManager.TrimAsync(true); _status.Text = Fa.Num(freed / 1048576) + L.T(" مگابایت آزاد شد. فایل‌های در حال استفاده و اطلاعات کتابخانه حفظ شدند.", " MB freed. Files in use and library data were kept."); }));
        panel.Children.Add(_status);
        panel.Children.Add(Add(L.T("ذخیره", "Save"), () =>
        {
            if (!int.TryParse(_limit.Text, out int limit) || limit is < 128 or > 32768 || !int.TryParse(_days.Text, out int days) || days is < 1 or > 365 || !int.TryParse(_memory.Text, out int memory) || memory is < 32 or > 512)
            { _status.Text = L.T("مقدارها باید در بازهٔ نوشته‌شده باشند.", "The values must be within the ranges shown."); return; }
            s.CacheLimitMb = limit; s.CacheRetentionDays = days; s.StreamMemoryMb = memory; s.StreamDiskCache = _disk.IsChecked == true; s.CacheFolder = _newFolder;
            SettingsService.Save(false); _status.Text = L.T("ذخیره شد؛ بافر برای رسانهٔ بعدی و محل جدید کش پس از اجرای دوباره اعمال می‌شود.", "Saved; the buffer applies from the next media and the new cache location after a restart.");
        }));
        Loaded += async (_, _) => { long size = await Task.Run(() => CacheManager.Size(AppPaths.CacheDir)); _status.Text = L.T("حجم فعلی کش: ", "Current cache size: ") + Fa.Num(size / 1048576) + L.T(" مگابایت", " MB"); };
    }
    private void RefreshFolders() => _folders.ItemsSource = SettingsService.Current.MediaFolders.ToList();
}
