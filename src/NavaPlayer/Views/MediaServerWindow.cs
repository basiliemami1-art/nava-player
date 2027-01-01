using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using NavaPlayer.Controls;
using NavaPlayer.Playback;
using NavaPlayer.Services;

namespace NavaPlayer.Views;

/// <summary>The films and songs of WebDAV and Jellyfin servers: folders to walk through, a double click plays.</summary>
public sealed class MediaServerWindow : Window
{
    private readonly MainWindow _owner;
    private readonly DockPanel _serverRow;
    private readonly ComboBox _servers = new() { MinHeight = 40, VerticalContentAlignment = VerticalAlignment.Center, DisplayMemberPath = nameof(MediaServerAccount.DisplayName) };
    private readonly Grid _nav;
    private readonly Button _back;
    private readonly TextBlock _path = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 10, 0), TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = FontWeights.SemiBold };
    private readonly TextBox _search = new() { MinHeight = 40, Padding = new Thickness(12, 8, 12, 8), VerticalContentAlignment = VerticalAlignment.Center };
    private readonly ListBox _list = new();
    private readonly WrapPanel _actions = new();
    private readonly TextBlock _status = ToolWindow.Dim("");
    private readonly StackPanel _notice = new() { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 420, Margin = new Thickness(12) };
    private readonly TextBlock _noticeGlyph = new() { FontSize = 34, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _noticeText = ToolWindow.Dim("");
    private readonly Button _noticeButton;
    private Action? _noticeAction;

    private readonly Stack<(string? Id, string Label)> _places = new();
    private List<ServerBrowseItem> _items = new();
    private string? _searched; // the words of a search on the server whose results are shown
    private CancellationTokenSource? _cts;
    private bool _filling;

    public MediaServerWindow(MainWindow owner)
    {
        _owner = owner;
        ToolWindow.Theme(this, owner, L.T("سرورهای شبکه", "Network servers"), 780, 580);
        MinWidth = 520;

        var root = new DockPanel { Margin = new Thickness(18) };
        Content = root;

        _serverRow = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var add = ToolWindow.Button(L.T("افزودن سرور…", "Add a server…"), () => Edit(null));
        add.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(add, Dock.Right);
        _serverRow.Children.Add(add);
        var more = Tool(Glyphs.Code(0xE712), L.T("این سرور…", "This server…"), OnServerMenu);
        DockPanel.SetDock(more, Dock.Right);
        _serverRow.Children.Add(more);
        AutomationProperties.SetName(_servers, L.T("سرور", "Server"));
        _servers.SelectionChanged += (_, _) => { if (!_filling) OpenServer(); };
        _serverRow.Children.Add(_servers);
        DockPanel.SetDock(_serverRow, Dock.Top);
        root.Children.Add(_serverRow);

        _nav = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        _nav.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _nav.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _nav.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
        _nav.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _back = Tool(Glyphs.Code(L.En ? 0xE72B : 0xE72A), L.T("برگشت (Alt و پیکان)", "Back (Alt+Left)"), Back);
        _nav.Children.Add(_back);
        Grid.SetColumn(_path, 1);
        Bidi.SetAuto(_path, "Keep");
        _nav.Children.Add(_path);
        AutomationProperties.SetName(_search, L.T("جستجو در سرور", "Search the server"));
        _search.TextChanged += (_, _) => OnSearchText();
        _search.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; SearchServer(); }
            else if (e.Key == Key.Down && _list.Items.Count > 0) { e.Handled = true; FocusList(); }
        };
        Grid.SetColumn(_search, 2);
        _nav.Children.Add(_search);
        var refresh = Tool(Glyphs.Refresh, L.T("دوباره خواندن (F5)", "Read again (F5)"), Reload);
        Grid.SetColumn(refresh, 3);
        _nav.Children.Add(refresh);
        DockPanel.SetDock(_nav, Dock.Top);
        root.Children.Add(_nav);

        var bottom = new DockPanel { Margin = new Thickness(0, 12, 0, 0), MinHeight = 38 };
        DockPanel.SetDock(_actions, Dock.Right);
        _actions.Children.Add(ToolWindow.Button(L.T("پخش", "Play"), () => _ = OpenAsync(false), primary: true));
        _actions.Children.Add(ToolWindow.Button(L.T("افزودن به صف", "Add to the queue"), () => _ = OpenAsync(true)));
        bottom.Children.Add(_actions);
        _status.VerticalAlignment = VerticalAlignment.Center;
        bottom.Children.Add(_status);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);

        _noticeGlyph.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        _noticeGlyph.SetResourceReference(TextBlock.ForegroundProperty, "TextDim");
        _noticeText.TextAlignment = TextAlignment.Center;
        _noticeText.Margin = new Thickness(0, 12, 0, 16);
        _noticeButton = ToolWindow.Button("", () => _noticeAction?.Invoke(), primary: true);
        _noticeButton.HorizontalAlignment = HorizontalAlignment.Center;
        _noticeButton.Margin = new Thickness(0);
        foreach (var part in new UIElement[] { _noticeGlyph, _noticeText, _noticeButton }) _notice.Children.Add(part);

        _list.SetResourceReference(StyleProperty, "PlainListBox");
        _list.SetResourceReference(ItemsControl.ItemContainerStyleProperty, "TextListItem");
        _list.ItemTemplate = RowTemplate();
        VirtualizingPanel.SetIsVirtualizing(_list, true);
        VirtualizingPanel.SetVirtualizationMode(_list, VirtualizationMode.Recycling);
        AutomationProperties.SetName(_list, L.T("فایل‌ها و پوشه‌ها", "Files and folders"));
        _list.MouseDoubleClick += (_, e) => { if (ItemsControl.ContainerFromElement(_list, (DependencyObject)e.OriginalSource) is ListBoxItem) _ = OpenAsync(false); };
        _list.SelectionChanged += (_, _) => ShowActions();
        _list.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; _ = OpenAsync(false); }
            else if (e.Key == Key.Back) { e.Handled = true; Back(); }
        };
        root.Children.Add(new Grid { Children = { _notice, _list } });

        Closed += (_, _) => _cts?.Cancel();
        PreviewKeyDown += OnKey;
        PreviewMouseDown += (_, e) => { if (e.ChangedButton == MouseButton.XButton1) { e.Handled = true; Back(); } };
        FillServers(null);
    }

    private static Button Tool(string glyph, string tip, Action run)
    {
        var b = new Button { Content = glyph, ToolTip = tip, Width = 40, Height = 40, Margin = new Thickness(6, 0, 0, 0) };
        b.SetResourceReference(StyleProperty, "IconButton");
        AutomationProperties.SetName(b, tip);
        b.Click += (_, _) => run();
        return b;
    }

    /// <summary>One line; only the lines in view are made, so a folder with thousands of files opens at once.</summary>
    private static DataTemplate RowTemplate() => (DataTemplate)XamlReader.Parse("""
        <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:c="clr-namespace:NavaPlayer.Controls;assembly=NavaPlayer">
          <Grid MinHeight="32" Background="Transparent" AutomationProperties.Name="{Binding Name}">
            <Grid.ColumnDefinitions><ColumnDefinition Width="34"/><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
            <TextBlock Text="{Binding Glyph}" FontFamily="{DynamicResource IconFont}" FontSize="15" Foreground="{DynamicResource Accent2Ink}" VerticalAlignment="Center"/>
            <TextBlock Grid.Column="1" Text="{Binding Name}" Foreground="{DynamicResource Text}" TextTrimming="CharacterEllipsis" VerticalAlignment="Center" c:Bidi.Auto="Right" ToolTip="{Binding Name}"/>
            <TextBlock Grid.Column="2" Text="{Binding MetaText}" Foreground="{DynamicResource TextDim}" FontSize="12.5" VerticalAlignment="Center" Margin="14,0,0,0"/>
          </Grid>
        </DataTemplate>
        """);

    private void OnKey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape)
        {
            e.Handled = true;
            if (_search.IsKeyboardFocused && _search.Text.Length > 0) _search.Clear(); else Close();
        }
        else if (key == Key.F5) { e.Handled = true; Reload(); }
        else if (key == (L.En ? Key.Left : Key.Right) && Keyboard.Modifiers == ModifierKeys.Alt || key == Key.BrowserBack) { e.Handled = true; Back(); }
        else if (key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; _search.Focus(); _search.SelectAll(); }
    }

    private MediaServerAccount? Account => _servers.SelectedItem as MediaServerAccount;

    private void FillServers(string? select)
    {
        _filling = true;
        var all = MediaServerService.Accounts();
        _servers.ItemsSource = all;
        _servers.SelectedItem = all.FirstOrDefault(a => a.Id == (select ?? SettingsService.Current.LastMediaServer)) ?? all.FirstOrDefault();
        _filling = false;
        _serverRow.Visibility = _nav.Visibility = all.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        OpenServer();
    }

    private void OpenServer()
    {
        _places.Clear();
        _searched = null;
        _filling = true; _search.Clear(); _filling = false;
        if (Account is not { } account)
        {
            Show(new());
            _status.Text = "";
            Notice(Glyphs.Server, L.T("فیلم‌ها و آهنگ‌های سرور خانگی یا ابری شما اینجا می‌آیند: Jellyfin، Emby یا هر سرور WebDAV مثل Nextcloud و Synology.",
                "The films and songs of your home or cloud server show up here: Jellyfin, Emby, or any WebDAV server such as Nextcloud and Synology."), L.T("افزودن سرور…", "Add a server…"), () => Edit(null));
            return;
        }
        if (SettingsService.Current.LastMediaServer != account.Id)
        {
            SettingsService.Current.LastMediaServer = account.Id;
            SettingsService.Save(false);
        }
        _search.Tag = account.Kind == "jellyfin" ? L.T("جستجو در سرور، Enter", "Search the server, Enter") : L.T("جستجو در این پوشه…", "Search this folder…");
        _places.Push((null, account.Name));
        _ = LoadAsync();
    }

    private void Notice(string glyph, string text, string? button = null, Action? run = null)
    {
        _noticeGlyph.Text = glyph;
        _noticeText.Text = Fa.KeepTokens(text);
        _noticeButton.Content = button;
        _noticeButton.Visibility = button != null ? Visibility.Visible : Visibility.Collapsed;
        _noticeAction = run;
        _notice.Visibility = Visibility.Visible;
        _list.Visibility = Visibility.Collapsed;
        ShowActions();
    }

    private async Task LoadAsync(string? search = null)
    {
        if (Account is not { } account || _places.Count == 0) return;
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        _back.IsEnabled = _places.Count > 1 || search != null;
        _path.Text = search != null ? L.T("جستجو: ", "Search: ") + search : string.Join(L.En ? "  ›  " : "  ‹  ", _places.Reverse().Select(p => p.Label));
        _status.Text = L.T("در حال خواندن از سرور…", "Reading from the server…");
        try
        {
            string? place = _places.Peek().Id;
            var items = account.Kind == "jellyfin"
                ? await MediaServerService.BrowseJellyfinAsync(account, place, search, cts.Token)
                : await MediaServerService.BrowseWebDavAsync(account, place, cts.Token);
            if (cts != _cts) return;
            _searched = search;
            _items = items;
            Show(items);
            if (items.Count == 0)
                Notice(search != null ? Glyphs.Search : Glyphs.Folder, search != null ? L.T("چیزی با این نام در سرور نیست.", "Nothing on the server has this name.") : L.T("در این پوشه فیلم یا آهنگی نیست.", "There are no films or songs in this folder."));
        }
        catch (Exception ex)
        {
            if (cts != _cts || cts.IsCancellationRequested) return;
            Log.Info("media server: " + ex.GetType().Name);
            _items = new();
            Show(_items);
            _status.Text = "";
            Notice(Glyphs.Warning, MediaServerService.Explain(ex), L.T("تلاش دوباره", "Try again"), () => _ = LoadAsync(search));
        }
    }

    private void Show(List<ServerBrowseItem> items)
    {
        _list.ItemsSource = items;
        _list.Visibility = items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _notice.Visibility = Visibility.Collapsed;
        _status.Text = items.Count > 0 ? Fa.Num(items.Count) + L.T(" مورد", items.Count == 1 ? " item" : " items") : "";
        if (items.Count > 0) { _list.SelectedIndex = 0; _list.ScrollIntoView(items[0]); }
        ShowActions();
        if (items.Count > 0 && !_search.IsKeyboardFocused) FocusList();
    }

    private void FocusList() => Dispatcher.BeginInvoke(() =>
    {
        if (_list.ItemContainerGenerator.ContainerFromIndex(Math.Max(0, _list.SelectedIndex)) is ListBoxItem row) row.Focus();
    }, System.Windows.Threading.DispatcherPriority.Input);

    private void ShowActions()
    {
        bool file = _list.Visibility == Visibility.Visible && _list.SelectedItem is ServerBrowseItem { IsFolder: false };
        _actions.Visibility = file ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Reload() => _ = LoadAsync(_searched);

    private void Back()
    {
        if (_searched != null) { _search.Clear(); return; } // back from the results to the folder
        if (_places.Count <= 1) return;
        _places.Pop();
        _filling = true; _search.Clear(); _filling = false;
        _ = LoadAsync();
    }

    /// <summary>A WebDAV folder is searched while typing; a Jellyfin server searches all of itself on Enter.</summary>
    private void OnSearchText()
    {
        if (_filling || Account is not { } account) return;
        var words = _search.Text.Trim();
        if (_searched != null) { if (words.Length == 0) { _searched = null; _ = LoadAsync(); } return; }
        if (account.Kind == "jellyfin" && words.Length > 0 || _items.Count == 0) return;
        var found = words.Length == 0 ? _items : _items.Where(i => Library.SearchIndex.Words(words).All(w => Library.SearchIndex.Fold(i.Name).Contains(w, StringComparison.Ordinal))).ToList();
        Show(found);
        if (found.Count == 0) Notice(Glyphs.Search, L.T("در این پوشه چیزی با این نام نیست.", "Nothing in this folder has this name."));
    }

    private void SearchServer()
    {
        var words = _search.Text.Trim();
        if (Account?.Kind == "jellyfin" && words.Length > 0) _ = LoadAsync(words);
        else if (_list.Items.Count > 0) FocusList();
    }

    private async Task OpenAsync(bool append)
    {
        if (Account is not { } account || _list.SelectedItem is not ServerBrowseItem chosen) return;
        if (chosen.IsFolder)
        {
            if (append) return;
            if (_searched != null) while (_places.Count > 1) _places.Pop();
            _places.Push((chosen.PathOrUrl, chosen.Name));
            _filling = true; _search.Clear(); _filling = false;
            await LoadAsync();
            return;
        }
        var vm = _owner.Vm;
        // the other episodes of the folder follow by themselves; search results have nothing to do with each other
        var group = append || _searched != null ? new List<ServerBrowseItem> { chosen } : _items.Where(i => !i.IsFolder && i.IsAudio == chosen.IsAudio).ToList();
        var queue = group.Select(i => MediaServerService.ToPlaylistItem(account, i)).ToList();
        var start = queue[Math.Max(0, group.IndexOf(chosen))];
        double? resume = chosen.ResumeSeconds > 15 ? chosen.ResumeSeconds : null;
        if (append && vm.HasMedia)
        {
            vm.Playlist.Add(start);
            _status.Text = L.T("به صف اضافه شد: ", "Added to the queue: ") + chosen.Name;
            return;
        }
        if (append) vm.Playlist.Add(start); else vm.Playlist.ReplaceWith(queue);
        _owner.ShowPage("player");
        vm.PlayItem(start, resume);
        Close();
        _owner.Activate();
    }

    private void OnServerMenu()
    {
        if (Account is not { } account) return;
        var menu = new ContextMenu { FlowDirection = L.Flow, PlacementTarget = _servers, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        void Item(string text, Action run) { var i = new MenuItem { Header = text }; i.Click += (_, _) => run(); menu.Items.Add(i); }
        Item(L.T("تغییر نشانی یا رمز…", "Change the address or password…"), () => Edit(account));
        Item(L.T("حذف از نوا…", "Remove from Nava…"), () => Remove(account));
        menu.IsOpen = true;
    }

    private void Remove(MediaServerAccount account)
    {
        if (MessageBox.Show(this, L.T($"سرور «{account.Name}» و رمزش از نوا پاک شود؟ به خود سرور دست نمی‌خورد.", $"Remove the server “{account.Name}” and its password from Nava? Nothing changes on the server itself."),
                Title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No, L.BoxOptions) != MessageBoxResult.Yes) return;
        MediaServerService.RemoveAccount(account.Id);
        FillServers(null);
    }

    private void Edit(MediaServerAccount? account)
    {
        var dialog = new MediaServerDialog(this, account);
        if (dialog.ShowDialog() == true) FillServers(dialog.Saved!.Id);
    }

    /// <summary>Test hook: "open name", "back", "search words", "play name", "state".</summary>
    internal void TestCommand(string command)
    {
        var (verb, arg) = command.IndexOf(' ') is > 0 and var i ? (command[..i], command[(i + 1)..]) : (command, "");
        void Select(string name) => _list.SelectedItem = _list.Items.Cast<ServerBrowseItem>().FirstOrDefault(x => x.Name == name);
        switch (verb)
        {
            case "open": case "play": Select(arg); _ = OpenAsync(false); break;
            case "queue": Select(arg); _ = OpenAsync(true); break;
            case "back": Back(); break;
            case "search": _search.Text = arg; SearchServer(); break;
            case "add": new MediaServerDialog(this, null).Show(); break;
            default: Log.Info($"server window: path='{_path.Text}' items={string.Join('|', _list.Items.Cast<ServerBrowseItem>().Select(x => x.Name))} notice='{(_notice.IsVisible ? _noticeText.Text : "")}' status='{_status.Text}'"); break;
        }
    }
}

/// <summary>The address and sign-in of one server; it is tried before it is saved.</summary>
internal sealed class MediaServerDialog : Window
{
    private readonly ComboBox _kind = new() { MinHeight = 40 };
    private readonly TextBox _url = Box(), _name = Box(), _user = Box();
    private readonly PasswordBox _password = new() { MinHeight = 40, Padding = new Thickness(12, 8, 12, 8), FlowDirection = FlowDirection.LeftToRight, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly TextBlock _example = ToolWindow.Dim(""), _note = ToolWindow.Dim("");
    private readonly Button _save;
    private readonly MediaServerAccount? _account;
    private readonly CancellationTokenSource _cts = new();

    public MediaServerAccount? Saved { get; private set; }

    private static TextBox Box() => new() { MinHeight = 40, Padding = new Thickness(12, 8, 12, 8), VerticalContentAlignment = VerticalAlignment.Center };

    public MediaServerDialog(Window owner, MediaServerAccount? account)
    {
        _account = account;
        ToolWindow.Theme(this, owner, account == null ? L.T("افزودن سرور", "Add a server") : L.T("تغییر سرور", "Change the server"), 480, 470);
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        var panel = new StackPanel { Margin = new Thickness(20) };
        Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = SystemParameters.WorkArea.Height - 80 };

        _kind.Items.Add(new ComboBoxItem { Content = L.T("Jellyfin یا Emby", "Jellyfin or Emby"), Tag = "jellyfin" });
        _kind.Items.Add(new ComboBoxItem { Content = L.T("WebDAV، مثل Nextcloud و Synology", "WebDAV, such as Nextcloud and Synology"), Tag = "webdav" });
        _kind.SelectedIndex = account?.Kind == "webdav" ? 1 : 0;
        _kind.IsEnabled = account == null;
        Field(L.T("نوع سرور", "Type"), _kind);
        _url.FlowDirection = _user.FlowDirection = FlowDirection.LeftToRight;
        Field(L.T("نشانی", "Address"), _url, _example);
        Field(L.T("نام کاربری", "User name"), _user);
        Field(L.T("رمز عبور", "Password"), _password);
        Field(L.T("نامی که در نوا دیده شود (اختیاری)", "The name shown in Nava (optional)"), _name);
        _example.FontSize = 12.5;
        _note.Margin = new Thickness(0, 2, 0, 0);
        AutomationProperties.SetLiveSetting(_note, AutomationLiveSetting.Polite);
        panel.Children.Add(_note);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 16, 0, 0) };
        _save = ToolWindow.Button(L.T("اتصال و ذخیره", "Connect and save"), () => _ = SaveAsync(), primary: true);
        _save.IsDefault = true;
        buttons.Children.Add(_save);
        var cancel = ToolWindow.Button(L.T("انصراف", "Cancel"), Close);
        cancel.IsCancel = true;
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);

        if (account != null) { _url.Text = account.BaseUrl; _user.Text = account.Username; _password.Password = account.Password; _name.Text = account.Name; }
        _kind.SelectionChanged += (_, _) => ShowHints();
        _url.TextChanged += (_, _) => ShowHints();
        ShowHints();
        Closed += (_, _) => _cts.Cancel();
        Loaded += (_, _) => { if (account == null) _url.Focus(); else _password.Focus(); };

        void Field(string label, Control box, TextBlock? hint = null)
        {
            var text = new TextBlock { Text = label, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 5) };
            text.SetResourceReference(TextBlock.ForegroundProperty, "Text");
            panel.Children.Add(text);
            AutomationProperties.SetName(box, label);
            panel.Children.Add(box);
            if (hint != null) { hint.Margin = new Thickness(2, 5, 0, 0); panel.Children.Add(hint); }
            (hint ?? (FrameworkElement)box).Margin = new Thickness(hint != null ? 2 : 0, hint != null ? 5 : 0, 0, 13);
        }
    }

    private string Kind => (string)((ComboBoxItem)_kind.SelectedItem).Tag;

    private void ShowHints()
    {
        _example.Text = L.T("نمونه: ", "Example: ") + Fa.Ltr(Kind == "jellyfin" ? "http://192.168.1.10:8096" : "https://cloud.example.com/dav/films");
        // plain http is usual at home; over the internet anyone on the way could read the password
        bool open = Uri.TryCreate(MediaServerService.NormalizeBaseUrl(_url.Text), UriKind.Absolute, out var uri) && uri.Scheme == "http" && uri.Host.Contains('.') && !Net.IsLocalOrPrivateHost(uri.Host);
        _note.Text = open ? L.T("این نشانی رمزگذاری ندارد و رمز شما در راه خوانده می‌شود. اگر سرور https دارد، همان را بنویسید.", "This address isn't encrypted, so your password can be read on the way. If the server has https, use that.") : "";
    }

    private async Task SaveAsync()
    {
        if (_url.Text.Trim().Length == 0) { _note.Text = L.T("نشانی سرور را بنویسید.", "Enter the server's address."); _url.Focus(); return; }
        var trial = new MediaServerAccount
        {
            Kind = Kind, Name = _name.Text.Trim(), BaseUrl = MediaServerService.NormalizeBaseUrl(_url.Text), Username = _user.Text.Trim(), Password = _password.Password,
        };
        if (_account != null) { trial.Id = _account.Id; trial.DeviceId = _account.DeviceId; }
        _save.IsEnabled = false;
        _note.Text = L.T("در حال اتصال…", "Connecting…");
        try
        {
            if (trial.Kind == "jellyfin") await MediaServerService.AuthenticateJellyfinAsync(trial, _cts.Token);
            else await MediaServerService.BrowseWebDavAsync(trial, null, _cts.Token);
            Saved = MediaServerService.SaveAccount(trial);
            DialogResult = true;
        }
        catch (Exception ex)
        {
            if (_cts.IsCancellationRequested) return;
            Log.Info("media server sign-in: " + ex.GetType().Name);
            _note.Text = Fa.KeepTokens(MediaServerService.Explain(ex));
        }
        finally { _save.IsEnabled = true; }
    }
}
