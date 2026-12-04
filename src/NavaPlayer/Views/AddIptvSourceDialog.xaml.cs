using System.IO;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using NavaPlayer.Services;

namespace NavaPlayer.Views;

/// <summary>The viewer's IPTV service: an Xtream account (server, user name, password) or an M3U list.</summary>
public partial class AddIptvSourceDialog : Window
{
    public IptvSource? Result { get; private set; }
    private bool _busy;

    public AddIptvSourceDialog()
    {
        InitializeComponent();
        Loaded += (_, _) => ServerBox.Focus();
    }

    private void OnMode(object sender, RoutedEventArgs e)
    {
        if (XtreamPanel == null) return;
        bool xc = ModeXtream.IsChecked == true;
        XtreamPanel.Visibility = xc ? Visibility.Visible : Visibility.Collapsed;
        M3uPanel.Visibility = xc ? Visibility.Collapsed : Visibility.Visible;
        ErrorText.Visibility = Visibility.Collapsed;
    }

    private string Password => ShowPass.IsChecked == true ? PassText.Text : PassBox.Password;

    private void OnShowPass(object sender, RoutedEventArgs e)
    {
        if (ShowPass.IsChecked == true) { PassText.Text = PassBox.Password; PassText.Visibility = Visibility.Visible; PassBox.Visibility = Visibility.Collapsed; }
        else { PassBox.Password = PassText.Text; PassBox.Visibility = Visibility.Visible; PassText.Visibility = Visibility.Collapsed; }
    }

    /// <summary>A whole M3U link of an Xtream panel pasted as the server fills all three fields.</summary>
    private void OnServerChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (XtreamAccount.FromM3uLink(ServerBox.Text) is { } acc) Fill(acc);
    }

    private void OnUrlChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (XtreamAccount.FromM3uLink(UrlBox.Text) is { } acc)
        {
            ModeXtream.IsChecked = true;
            Fill(acc);
            TestResult.Text = L.T("این لینکِ یک حساب Xtream است؛ با نام کاربری و رمز، فیلم‌ها و سریال‌ها و راهنمای برنامه هم در دسترس است.", "This is an Xtream account link; with the username and password, movies, series and the program guide are available too.");
        }
    }

    private void Fill(XtreamAccount acc)
    {
        ServerBox.Text = acc.Server;
        UserBox.Text = acc.User;
        PassBox.Password = acc.Password;
        PassText.Text = acc.Password;
    }

    private XtreamAccount? ReadAccount()
    {
        var server = ServerBox.Text.Trim();
        if (server.Length == 0 || UserBox.Text.Trim().Length == 0 || Password.Length == 0)
        {
            ShowError(L.T("آدرس سرور، نام کاربری و رمز را وارد کنید.", "Enter the server address, username and password."));
            return null;
        }
        return new XtreamAccount(XtreamAccount.NormalizeServer(server), UserBox.Text.Trim(), Password);
    }

    private async void OnTest(object sender, RoutedEventArgs e) => await TestAsync();

    private async Task<XtreamAccountInfo?> TestAsync()
    {
        if (_busy || ReadAccount() is not { } acc) return null;
        _busy = true;
        TestButton.IsEnabled = OkButton.IsEnabled = false;
        ErrorText.Visibility = Visibility.Collapsed;
        TestResult.Foreground = (System.Windows.Media.Brush)FindResource("TextDim");
        TestResult.Text = L.T("در حال اتصال به سرور…", "Connecting to the server…");
        try
        {
            var info = await new XtreamClient(acc).LoginAsync(CancellationToken.None);
            var parts = new List<string> { info.Active ? L.T("✓ حساب فعال است", "✓ Account active") : L.T("✗ حساب فعال نیست (", "✗ Account not active (") + info.Status + ")" };
            if (info.Expires is { } exp) parts.Add(L.T("اعتبار تا ", "Valid until ") + Fa.Digits(exp.ToString("yyyy/MM/dd")) + " (" + Fa.Digits(Math.Max(0, (int)(exp - DateTime.Now).TotalDays).ToString()) + L.T(" روز)", " days)"));
            if (info.MaxConnections > 0) parts.Add(L.T("هم‌زمان ", " ") + Fa.Digits(info.MaxConnections.ToString()) + L.T(" اتصال", " simultaneous connections"));
            if (info.Trial) parts.Add(L.T("آزمایشی", "Trial"));
            TestResult.Foreground = (System.Windows.Media.Brush)FindResource(info.Active ? "Success" : "Danger");
            TestResult.Text = Fa.Join(parts);
            return info;
        }
        catch (XtreamException ex)
        {
            TestResult.Text = "";
            ShowError(ex.Message);
            return null;
        }
        finally
        {
            _busy = false;
            TestButton.IsEnabled = OkButton.IsEnabled = true;
        }
    }

    private void OnBrowse(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Title = L.T("فهرست شبکه‌ها", "Channel list"), Filter = L.T("فهرست M3U|*.m3u;*.m3u8|همهٔ فایل‌ها|*.*", "M3U playlist|*.m3u;*.m3u8|All files|*.*") };
        if (dlg.ShowDialog(this) != true) return;
        UrlBox.Text = dlg.FileName;
        if (NameBox.Text.Trim().Length == 0) NameBox.Text = Path.GetFileNameWithoutExtension(dlg.FileName);
    }

    private async void OnOk(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var name = NameBox.Text.Trim();
        if (ModeXtream.IsChecked == true)
        {
            if (ReadAccount() is not { } acc) return;
            // the account is checked before it is kept: a typo is found now, not on the TV page
            var info = await TestAsync();
            if (info == null) return;
            Result = new IptvSource
            {
                Kind = "xtream",
                Name = name.Length > 0 ? name : new Uri(acc.Server).Host,
                Server = acc.Server,
                Username = acc.User,
                Password = acc.Password,
            };
            DialogResult = true;
            return;
        }
        var url = UrlBox.Text.Trim();
        bool file = File.Exists(url);
        if (!file && !(Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https"))
        {
            ShowError(L.T("لینک (http/https) یا فایل فهرست را وارد کنید.", "Enter a link (http/https) or a playlist file."));
            return;
        }
        var epg = EpgBox.Text.Trim();
        if (name.Length == 0) name = file ? Path.GetFileNameWithoutExtension(url) : new Uri(url).Host;
        Result = new IptvSource { Name = name, Url = url, EpgUrl = epg.Length > 0 ? epg : null };
        DialogResult = true;
    }

    private void ShowError(string text)
    {
        ErrorText.Text = text;
        ErrorText.Visibility = Visibility.Visible;
    }

    /// <summary>Test hook: "server|user|pass" then OK.</summary>
    internal void TestFill(string arg)
    {
        var p = arg.Split('|');
        ModeXtream.IsChecked = true;
        Fill(new XtreamAccount(p[0], p[1], p[2]));
        if (p.Length > 3) NameBox.Text = p[3];
        OnOk(this, new RoutedEventArgs());
    }

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { DialogResult = false; e.Handled = true; }
    }

    private void OnDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && e.OriginalSource is System.Windows.Controls.Border or System.Windows.Controls.StackPanel or System.Windows.Controls.Grid)
            try { DragMove(); } catch { }
    }
}
