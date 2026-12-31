using SimplePod.Core.Presentation;
using SimplePod.Core.Storage;

namespace SimplePod.App.Pages;

public sealed record EpisodeRow(Episode Episode)
{
    public string Title => Episode.Title;

    public string Details { get; } = EpisodeText.Details(Episode);

    public double TitleOpacity => Episode.Status.State == PlayState.Played ? 0.55 : 1;
}
