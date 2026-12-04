using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using NavaPlayer.Playback;

namespace NavaPlayer.Views;

public partial class PlayerDrawer
{
    private Point _queueDragStart;
    private bool _queueWasDragged;
    private void InitializeQueueDrag()
    {
        PlaylistList.AllowDrop = true;
        VirtualizingPanel.SetIsVirtualizing(PlaylistList, true);
        VirtualizingPanel.SetVirtualizationMode(PlaylistList, VirtualizationMode.Recycling);
        PlaylistList.PreviewMouseLeftButtonDown += (_, e) => { _queueWasDragged = false; _queueDragStart = e.GetPosition(PlaylistList); };
        PlaylistList.PreviewMouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed || _queueWasDragged) return;
            var p = e.GetPosition(PlaylistList);
            if (Math.Abs(p.Y - _queueDragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            if (ItemsControl.ContainerFromElement(PlaylistList, e.OriginalSource as DependencyObject) is not ListBoxItem row || row.DataContext is not PlaylistItem item) return;
            _queueWasDragged = true;
            DragDrop.DoDragDrop(PlaylistList, new DataObject("NavaQueueItem", item), DragDropEffects.Move);
        };
        PlaylistList.Drop += (_, e) =>
        {
            if (e.Data.GetData("NavaQueueItem") is not PlaylistItem item || _vm == null) return;
            var row = ItemsControl.ContainerFromElement(PlaylistList, e.OriginalSource as DependencyObject) as ListBoxItem;
            int index = row?.DataContext is PlaylistItem target ? _vm.Playlist.IndexOf(target) : _vm.Playlist.Count - 1;
            _vm.MovePlaylistItem(item, index); e.Handled = true;
        };
    }
    private void OnQueueTools(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { FlowDirection = L.Flow };
        void Add(string text, Action run) { var item = new MenuItem { Header = text }; item.Click += (_, _) => run(); menu.Items.Add(item); }
        Add(L.T("باز کردن فهرست ذخیره‌شده…", "Open a saved list…"), () =>
        {
            var dlg = new OpenFileDialog { Filter = "M3U playlist|*.m3u;*.m3u8" };
            if (dlg.ShowDialog() == true) try { _vm?.ImportQueue(dlg.FileName); } catch (Exception ex) { _vm?.ShowMessage("\uE783", ex.Message); }
        });
        Add(L.T("افزودن یک فهرست به صف…", "Add a list to the queue…"), () =>
        {
            var dlg = new OpenFileDialog { Filter = "M3U playlist|*.m3u;*.m3u8" };
            if (dlg.ShowDialog() == true) try { _vm?.ImportQueue(dlg.FileName, true); } catch (Exception ex) { _vm?.ShowMessage("\uE783", ex.Message); }
        });
        Add(L.T("مرتب‌سازی بر اساس نام", "Sort by name"), () => _vm?.SortQueue());
        Add(L.T("مرتب‌سازی بر اساس مدت", "Sort by duration"), () => _vm?.SortQueue(true));
        Add(L.T("حذف موارد تکراری", "Remove duplicates"), () => { int count = _vm?.RemoveQueueDuplicates() ?? 0; _vm?.ShowMessage("\uE8FD", Services.Fa.Num(count) + L.T(" مورد تکراری حذف شد", " duplicates removed")); });
        menu.PlacementTarget = sender as UIElement; menu.IsOpen = true;
    }
}
