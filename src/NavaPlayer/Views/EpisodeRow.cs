using CommunityToolkit.Mvvm.ComponentModel;
using NavaPlayer.Library;
using NavaPlayer.Services;

namespace NavaPlayer.Views;

/// <summary>One local episode file in the series details panel.</summary>
public sealed partial class EpisodeRow : ObservableObject
{
    public required string Path { get; init; }
    public required int Season { get; init; }
    public required int Number { get; init; }
    public int? NumberEnd { get; init; }
    public required string Title { get; init; }
    public string? Meta { get; init; }
    public string? Overview { get; init; }
    public double Progress { get; init; }
    public bool Watched { get; init; }
    /// <summary>The episode watched most recently (highlighted).</summary>
    public bool IsLast { get; init; }
    public EpisodeMeta? Info { get; init; }

    [ObservableProperty] private string? _still;

    public string NumberText => Fa.Num(Number) + (NumberEnd is { } e ? "–" + Fa.Num(e) : "");
    public bool HasProgress => Progress > 0.01;
    public string? StateText => Watched ? L.T("✓ دیده شد", "✓ Watched") : IsLast && HasProgress ? L.T("ادامه", "Continue") : HasProgress ? Fa.Percent(Progress) : null;
}
