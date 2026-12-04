using System.IO;
using NavaPlayer.Library;

namespace NavaPlayer.Playback;

public sealed partial class PlayerViewModel
{
    public string MusicArtistAlbum { get; private set; } = "";
    public string? MusicCover { get; private set; }
    private async void UpdateMusicPresentation()
    {
        MusicArtistAlbum = ""; MusicCover = null;
        OnPropertyChanged(nameof(MusicArtistAlbum)); OnPropertyChanged(nameof(MusicCover));
        if (_current is not { Kind: MediaKind.File } item || !IsAudioFile(item.Source)) return;
        var entry = MediaCatalog.Entries.FirstOrDefault(e => e.Path.Equals(item.Source, StringComparison.OrdinalIgnoreCase));
        if (entry == null)
        {
            try
            {
                entry = await Task.Run(() =>
                {
                    var e = new CatalogEntry { Path = item.Source, Title = Path.GetFileNameWithoutExtension(item.Source), Audio = true,
                        Fingerprint = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(item.Source))) };
                    MusicTagReader.Read(e); return e;
                });
            }
            catch { return; }
        }
        if (_current != item) return;
        if (entry.Title.Length > 0) Title = entry.Title;
        MusicArtistAlbum = string.Join(" · ", new[] { entry.Artist, entry.Album }.Where(s => s.Length > 0));
        MusicCover = entry.Cover != null && File.Exists(entry.Cover) ? entry.Cover : null;
        OnPropertyChanged(nameof(MusicArtistAlbum)); OnPropertyChanged(nameof(MusicCover));
    }
}
