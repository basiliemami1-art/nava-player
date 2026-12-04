using System.IO;
using System.Windows.Media.Imaging;

namespace NavaPlayer.Services;

public static class ThumbnailHelper
{
    /// <summary>Re-encodes an mpv screenshot as a small JPEG and deletes the full-size original.</summary>
    public static string Shrink(string rawPath, int width)
    {
        for (int i = 0; i < 20 && !File.Exists(rawPath); i++) Thread.Sleep(100);
        if (!File.Exists(rawPath)) throw new FileNotFoundException("screenshot not written", rawPath);

        var bmp = new BitmapImage();
        using (var fs = new FileStream(rawPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = width;
            bmp.StreamSource = fs;
            bmp.EndInit();
        }
        bmp.Freeze();

        var outPath = Path.Combine(Path.GetDirectoryName(rawPath)!, "t_" + Path.GetFileName(rawPath));
        var enc = new JpegBitmapEncoder { QualityLevel = 82 };
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using (var os = File.Create(outPath)) enc.Save(os);
        try { File.Delete(rawPath); } catch { /* ignore */ }
        return outPath;
    }
}
