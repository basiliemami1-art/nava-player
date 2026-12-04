using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using NavaPlayer.Services;

namespace NavaPlayer.Views;

/// <summary>The "download this video" menu: best quality first, then lower resolutions, MP4 and audio.</summary>
internal static class DownloadMenu
{
    /// <param name="heights">Resolutions the source offers (unknown for the YouTube page: a standard list is shown).</param>
    public static ContextMenu Build(UIElement target, IReadOnlyCollection<int>? heights, Action<DownloadOption> pick)
    {
        var menu = new ContextMenu { PlacementTarget = target, Placement = PlacementMode.Bottom, FlowDirection = L.Flow };
        bool ffmpeg = DownloadService.HasFfmpeg;
        var known = (heights ?? Array.Empty<int>()).Where(h => h >= 144).Distinct().OrderByDescending(h => h).ToList();
        int max = known.Count > 0 ? known[0] : 0;

        MenuItem Item(string header, string glyph, string? gesture, Action click)
        {
            var mi = new MenuItem
            {
                Header = header,
                InputGestureText = gesture ?? "",
                Icon = new TextBlock { Text = glyph, FontFamily = (FontFamily)Application.Current.FindResource("IconFont"), FontSize = 14 },
            };
            mi.Click += (_, _) => click();
            return mi;
        }

        menu.Items.Add(Item(L.T("دانلود با بیشترین کیفیت", "Download in best quality"), "",
            max > 0 ? Fa.Digits(max.ToString(CultureInfo.InvariantCulture)) + "p" + (ffmpeg ? " · MKV" : "") : (ffmpeg ? "MKV" : null),
            () => pick(new DownloadOption(DownloadKind.Best))));

        var lower = known.Count > 0 ? known.Skip(1).Where(h => h is 2160 or 1440 or 1080 or 720 or 480 or 360).ToList()
                                    : new List<int> { 1080, 720, 480 };
        foreach (var h in lower)
        {
            int height = h;
            menu.Items.Add(Item(L.T("کیفیت ", "Quality ") + Fa.Digits(h.ToString(CultureInfo.InvariantCulture)) + "p", "", null,
                () => pick(new DownloadOption(DownloadKind.Height, height))));
        }

        menu.Items.Add(new Separator());
        menu.Items.Add(Item(L.T("MP4 سازگار با همهٔ دستگاه‌ها", "MP4 that plays on every device"), "", "H.264", () => pick(new DownloadOption(DownloadKind.Mp4))));
        menu.Items.Add(Item(L.T("فقط صدا", "Audio only"), "", "M4A", () => pick(new DownloadOption(DownloadKind.Audio))));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item(L.T("باز کردن پوشهٔ دانلودها", "Open the downloads folder"), "", null, () => DownloadService.OpenFolder()));
        if (!ffmpeg)
        {
            // Without ffmpeg the separate best video + audio streams can't be joined.
            menu.Items.Add(new MenuItem
            {
                Header = L.T("ffmpeg پیدا نشد: بهترین نسخهٔ تک‌فایلی دانلود می‌شود", "ffmpeg not found: the best single-file version is downloaded"),
                IsEnabled = false,
            });
        }
        return menu;
    }
}
