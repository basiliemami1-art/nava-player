using System.ComponentModel;
using System.IO;
using System.Windows.Threading;
using NavaPlayer.Playback;
using Windows.Media;
using Windows.Storage;
using Windows.Storage.Streams;

namespace NavaPlayer.Services;

/// <summary>
/// Windows System Media Transport Controls: keyboard media keys, the Windows 11 media flyout
/// (title, channel, artwork, timeline) and lock-screen controls follow the player.
/// </summary>
public sealed class MediaSession : IDisposable
{
    private readonly SystemMediaTransportControls _smtc;
    private readonly PlayerViewModel _vm;
    private readonly Dispatcher _ui;
    private readonly DispatcherTimer _timelineTimer;
    private string _shownKey = "";
    private int _artGen;

    private MediaSession(SystemMediaTransportControls smtc, PlayerViewModel vm, Dispatcher ui)
    {
        _smtc = smtc;
        _vm = vm;
        _ui = ui;
        _smtc.IsPlayEnabled = _smtc.IsPauseEnabled = _smtc.IsStopEnabled = true;
        _smtc.IsNextEnabled = _smtc.IsPreviousEnabled = true;
        _smtc.IsFastForwardEnabled = _smtc.IsRewindEnabled = true;
        _smtc.ButtonPressed += OnButton;
        _smtc.PlaybackPositionChangeRequested += (_, a) =>
            _ui.BeginInvoke(() => _vm.Seek(a.RequestedPlaybackPosition.TotalSeconds));
        _smtc.PlaybackRateChangeRequested += (_, a) => _ui.BeginInvoke(() => _vm.SetSpeed(a.RequestedPlaybackRate));

        _vm.PropertyChanged += OnVm;
        _vm.SeekPerformed += UpdateTimeline;
        _timelineTimer = new DispatcherTimer(TimeSpan.FromSeconds(5), DispatcherPriority.Background, (_, _) => UpdateTimeline(), ui);
        Update();
    }

    public static MediaSession? TryCreate(IntPtr hwnd, PlayerViewModel vm, Dispatcher ui)
    {
        try
        {
            var smtc = SystemMediaTransportControlsInterop.GetForWindow(hwnd);
            return new MediaSession(smtc, vm, ui);
        }
        catch (Exception ex)
        {
            Log.Warn("media controls unavailable: " + ex.Message);
            return null;
        }
    }

    private void OnButton(SystemMediaTransportControls sender, SystemMediaTransportControlsButtonPressedEventArgs a)
    {
        _ui.BeginInvoke(() =>
        {
            switch (a.Button)
            {
                case SystemMediaTransportControlsButton.Play: if (_vm.IsPaused || !_vm.HasMedia) _vm.PlayPause(); break;
                case SystemMediaTransportControlsButton.Pause: if (!_vm.IsPaused) _vm.PlayPause(); break;
                case SystemMediaTransportControlsButton.Stop: _vm.Stop(); break;
                case SystemMediaTransportControlsButton.Next: _vm.Next(); break;
                case SystemMediaTransportControlsButton.Previous: _vm.Previous(); break;
                case SystemMediaTransportControlsButton.FastForward: _vm.SeekRelative(10); break;
                case SystemMediaTransportControlsButton.Rewind: _vm.SeekRelative(-10); break;
            }
        });
    }

    private void OnVm(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(PlayerViewModel.IsPaused):
            case nameof(PlayerViewModel.HasMedia):
            case nameof(PlayerViewModel.Title):
            case nameof(PlayerViewModel.DisplayTitle):
            case nameof(PlayerViewModel.DisplaySubtitle):
            case nameof(PlayerViewModel.MediaInfo):
            case nameof(PlayerViewModel.IsAudioOnly):
            case nameof(PlayerViewModel.Duration):
                Update();
                break;
        }
    }

    private void Update()
    {
        try
        {
            if (!_vm.HasMedia)
            {
                _smtc.PlaybackStatus = MediaPlaybackStatus.Stopped;
                _smtc.IsEnabled = _vm.Playlist.Count > 0;
                _timelineTimer.Stop();
                return;
            }
            _smtc.IsEnabled = true;
            _smtc.PlaybackStatus = _vm.IsPaused ? MediaPlaybackStatus.Paused : MediaPlaybackStatus.Playing;
            if (_vm.IsPaused) _timelineTimer.Stop(); else _timelineTimer.Start();

            var item = _vm.Current;
            var key = $"{item?.Source}|{_vm.DisplayTitle}|{_vm.DisplaySubtitle}|{_vm.IsAudioOnly}|{item?.Thumbnail}|{_vm.MediaInfo?.PosterFile}";
            if (key != _shownKey)
            {
                _shownKey = key;
                UpdateDisplay(item);
            }
            UpdateTimeline();
        }
        catch (Exception ex) { Log.Warn("media controls update failed: " + ex.Message); }
    }

    private void UpdateDisplay(PlaylistItem? item)
    {
        var d = _smtc.DisplayUpdater;
        d.ClearAll();
        var title = string.IsNullOrWhiteSpace(_vm.DisplayTitle) ? _vm.Title : _vm.DisplayTitle;
        var subtitle = (string.IsNullOrWhiteSpace(_vm.DisplaySubtitle) ? null : _vm.DisplaySubtitle)
                       ?? item?.Resolved?.Uploader
                       ?? (item?.Kind == MediaKind.File ? Path.GetFileName(Path.GetDirectoryName(item.Source)) : null)
                       ?? "Nava Player";
        if (_vm.IsAudioOnly)
        {
            d.Type = MediaPlaybackType.Music;
            d.MusicProperties.Title = title;
            d.MusicProperties.Artist = subtitle;
        }
        else
        {
            d.Type = MediaPlaybackType.Video;
            d.VideoProperties.Title = title;
            d.VideoProperties.Subtitle = subtitle;
        }
        d.Update();
        _ = SetArtworkAsync(item, ++_artGen);
    }

    /// <summary>Artwork: the poster of a recognised movie/show, the YouTube thumbnail, or a grabbed frame.</summary>
    private async Task SetArtworkAsync(PlaylistItem? item, int gen)
    {
        try
        {
            RandomAccessStreamReference? art = null;
            var thumb = _vm.MediaInfo?.PosterFile ?? item?.Thumbnail ?? (item != null ? HistoryService.Find(item.Source)?.Thumbnail : null);
            if (thumb != null && Uri.TryCreate(thumb, UriKind.Absolute, out var u) && u.Scheme is "http" or "https")
                art = RandomAccessStreamReference.CreateFromUri(u);
            else if (thumb != null && File.Exists(thumb))
                art = RandomAccessStreamReference.CreateFromFile(await StorageFile.GetFileFromPathAsync(thumb));
            if (gen != _artGen) return;
            var d = _smtc.DisplayUpdater;
            d.Thumbnail = art;
            d.Update();
        }
        catch (Exception ex) { Log.Info("media controls artwork: " + ex.Message); }
    }

    private void UpdateTimeline()
    {
        try
        {
            if (!_vm.HasMedia || _vm.IsLive || _vm.Duration <= 0) return;
            var tl = new SystemMediaTransportControlsTimelineProperties
            {
                StartTime = TimeSpan.Zero,
                MinSeekTime = TimeSpan.Zero,
                EndTime = TimeSpan.FromSeconds(_vm.Duration),
                MaxSeekTime = TimeSpan.FromSeconds(_vm.Duration),
                Position = TimeSpan.FromSeconds(Math.Clamp(_vm.Position, 0, _vm.Duration)),
            };
            _smtc.UpdateTimelineProperties(tl);
            _smtc.PlaybackRate = _vm.Speed;
        }
        catch (Exception ex) { Log.Info("media controls timeline: " + ex.Message); }
    }

    public void Dispose()
    {
        _timelineTimer.Stop();
        _vm.PropertyChanged -= OnVm;
        _vm.SeekPerformed -= UpdateTimeline;
        try
        {
            _smtc.DisplayUpdater.ClearAll();
            _smtc.DisplayUpdater.Update();
            _smtc.IsEnabled = false;
        }
        catch { /* shutting down */ }
    }
}
