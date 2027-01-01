using NavaPlayer.Services;

namespace NavaPlayer.Playback;

/// <summary>
/// Closed captions of live channels (EIA-608 carried in the picture: MTV, Nick, VH1 and most US channels).
/// The caption track often shows up a few seconds after the channel opens — after the automatic start has
/// already found nothing — so the Persian subtitles start when it appears. On TV, Persian is a mode: turned
/// on for one channel it carries to the next channel with captions, turned off it stays off. Channels seen
/// with captions are remembered: they get a mark and a group of their own in the channel list.
/// </summary>
public sealed partial class PlayerViewModel
{
    /// <summary>The viewer turned Persian on while watching TV (it follows them from channel to channel).</summary>
    private bool _tvPersianWanted;
    /// <summary>The viewer turned it off while watching TV: the automatic start leaves channels alone.</summary>
    private bool _tvPersianDeclined;
    /// <summary>The regular start ran for the file now playing (reset when a new file starts).</summary>
    private bool _persianTriedThisFile;

    /// <summary>The C button / Persian switch, while a channel plays.</summary>
    private void NoteTvPersianChoice(bool on)
    {
        if (_current?.Channel == null) return;
        _tvPersianWanted = on;
        _tvPersianDeclined = !on;
    }

    /// <summary>Automatic start allowed on this channel even with "translate automatically" off.</summary>
    private bool TvPersianWanted => _current?.Channel != null && _tvPersianWanted;

    /// <summary>mpv's track list changed (not the read at file load): a caption track may just have appeared.</summary>
    private void OnTracksForLiveCaptions()
    {
        if (!HasMedia || _current?.Channel is not { } channel) return;
        if (SubtitleTracks.Any(t => (t.Codec ?? "").StartsWith("eia_", StringComparison.OrdinalIgnoreCase))) RememberCaptionChannel(channel.Key);
        var cc = SubtitleTracks.FirstOrDefault(t => t.IsText && !t.IsPersian);
        if (cc == null) return;
        if (Hearing && !_hearSoundOnly && !SubtitleTracks.Any(t => t.IsSelected)) // listened to already: the track is watched for words
        {
            Mpv.SetString("sid", cc.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
            return;
        }
        // only once the regular start at file load has had its go (and found nothing)
        if (!_persianTriedThisFile || _session != null || PersianOn || PersianBusy) return;
        if ((DateTime.UtcNow - _channelLoadedAt).TotalSeconds > 120) return; // a late track on a long-running channel: the viewer decides
        bool wanted = _tvPersianWanted || (SettingsService.Current.TranslateEnabled && !_tvPersianDeclined);
        if (!wanted) return;
        Log.Info($"live captions: {cc.Codec} track appeared {(DateTime.UtcNow - _channelLoadedAt).TotalSeconds:0.0}s after the channel opened, starting Persian subtitles");
        _ = StartPersianAsync(userInitiated: false);
    }

    /// <summary>Channels known to carry captions (keys), newest last.</summary>
    public static bool HasKnownCaptions(string channelKey) => SettingsService.Current.IptvCaptionChannels.Contains(channelKey);

    private static void RememberCaptionChannel(string key)
    {
        var list = SettingsService.Current.IptvCaptionChannels;
        if (list.Contains(key)) return;
        list.Add(key);
        if (list.Count > 1500) list.RemoveAt(0);
        SettingsService.Save(notify: false);
        Log.Info("live captions: channel remembered as captioned");
        CaptionChannelsChanged?.Invoke();
    }

    /// <summary>A channel was found to carry captions (the TV page refreshes its marks and group).</summary>
    public static event Action? CaptionChannelsChanged;

    // ------------------------------------------------------------ caption field
    // Captions travel in two fields. FFmpeg's decoder takes, on "auto", the field of the first data it sees,
    // valid or not, and on many restreamed channels that is the wrong one: the screen fills with
    // "P@P@hÑhÑ…" (and "columns exceeding screen width") while the words sit in the other field.
    // The decoder can also get stuck in junk on the right field (at an ad break the restream passes on badly)
    // until it is opened again. So whenever the captions read as junk for a while, the decoder is opened
    // again on the next field, for as long as the channel plays; the field that reads as words is kept for
    // the channel and becomes the first guess for channels not seen yet.

    private static readonly string[] CaptionFields = { "auto", "second", "first" };
    /// <summary>The field the decoder is set to for this file (null: not a channel, mpv's default).</summary>
    private string? _ccField;
    private int _ccJunk, _ccGood, _ccTries;
    private long _ccTriedAt;
    /// <summary>The field set now has read as words in this file: when junk comes, it is opened again first.</summary>
    private bool _ccFieldWorked;
    /// <summary>When the caption track last showed any text (a decoder can also get stuck showing nothing).</summary>
    private long _ccTextAt;
    private string? _ccLastText;

    /// <summary>A new file starts: a channel's decoder opens on the field known for it (or the last one that worked).</summary>
    private void ApplyCaptionField()
    {
        _ccJunk = _ccGood = _ccTries = 0;
        _ccTriedAt = 0;
        _ccFieldWorked = false;
        _ccTextAt = Environment.TickCount64;
        _ccLastText = null;
        string? field = null;
        if (_current?.Channel is { } channel)
        {
            var s = SettingsService.Current;
            field = s.IptvCaptionField.TryGetValue(channel.Key, out var f) ? f : s.IptvCaptionFieldDefault;
            if (Array.IndexOf(CaptionFields, field) < 0) field = "auto";
        }
        if (field == _ccField) return;
        _ccField = field;
        Mpv.SetString("sub-lavc-o", field == null ? "" : "data_field=" + field);
    }

    /// <summary>A line of the selected caption track: junk from the wrong field moves the decoder to the next one.</summary>
    private void WatchCaptionField(string? text)
    {
        if (_ccField == null || _current?.Channel is not { } channel) return;
        text = text?.Trim();
        if (string.IsNullOrEmpty(text)) { _ccLastText = null; return; } // the same junk again after a blank counts again
        _ccTextAt = Environment.TickCount64;
        if (text == _ccLastText) return;
        _ccLastText = text;
        if (SubtitleTracks.FirstOrDefault(t => t.IsSelected) is not { } track || !IsJustInTime(track)) return;
        if (Translation.TranslationSession.LooksLikeText(text))
        {
            _ccJunk = _ccTries = 0;
            if (++_ccGood == 3)
            {
                _ccFieldWorked = true;
                RememberCaptionField(channel.Key, _ccField);
            }
            return;
        }
        if (text.Count(char.IsLetter) == 0 || text.Count(c => !char.IsWhiteSpace(c)) < 2) return; // "♪ ♪" is not junk
        if (++_ccJunk < 4) return;
        // each field gets a few seconds to show words; after a round of all of them without any, a pause
        long now = Environment.TickCount64;
        if (now - _ccTriedAt < (_ccTries >= CaptionFields.Length ? 15000 : 2500)) return;
        if (_ccTries >= CaptionFields.Length) _ccTries = 0;
        _ccTries++;
        _ccTriedAt = now;
        ReopenCaptions(track, $"field {_ccField} reads as junk (\"{(text.Length > 12 ? text[..12] : text)}\")");
    }

    /// <summary>Persian subtitles are on and the caption track has shown nothing for a long while: its decoder is opened again.</summary>
    private void CheckCaptionSilence()
    {
        if (_ccField == null || !_liveMode || _liveSrc is not { } src || !IsJustInTime(src)) return;
        if (_session is { Units.Count: 0 } empty && (empty.SourceLooksBroken || Environment.TickCount64 - _ccTextAt > 15000)
            && HearInsteadOfCaptions(empty.SourceLooksBroken ? "the captions are junk" : "the caption track is empty")) return;
        if (Environment.TickCount64 - _ccTextAt < 40000) return;
        if (SubtitleTracks.FirstOrDefault(t => t.IsSelected) is not { } track || !IsJustInTime(track)) return;
        ReopenCaptions(track, "no caption text for 40 s");
    }

    /// <summary>Opens the caption decoder again: on the same field when it has read as words here (stuck), else on the next one.</summary>
    private void ReopenCaptions(TrackItem track, string why)
    {
        string from = _ccField ?? "auto";
        if (_ccFieldWorked) _ccFieldWorked = false;
        else _ccField = CaptionFields[(Array.IndexOf(CaptionFields, from) + 1) % CaptionFields.Length];
        _ccJunk = _ccGood = 0;
        _ccLastText = null;
        _ccTextAt = Environment.TickCount64;
        Log.Info($"live captions: {why}, opening the decoder again on field {_ccField}");
        Mpv.SetString("sub-lavc-o", "data_field=" + _ccField);
        // the decoder reads its options when the track is selected
        string id = track.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Mpv.SetString("sid", "no");
        Mpv.SetString("sid", id);
    }

    private static void RememberCaptionField(string key, string field)
    {
        var s = SettingsService.Current;
        bool known = s.IptvCaptionField.TryGetValue(key, out var old) && old == field;
        if (known && s.IptvCaptionFieldDefault == field) return;
        if (!known && s.IptvCaptionField.Count >= 1500) s.IptvCaptionField.Remove(s.IptvCaptionField.Keys.First());
        s.IptvCaptionField[key] = field;
        s.IptvCaptionFieldDefault = field;
        SettingsService.Save(notify: false);
        Log.Info($"live captions: field {field} reads as words, remembered");
    }
}
