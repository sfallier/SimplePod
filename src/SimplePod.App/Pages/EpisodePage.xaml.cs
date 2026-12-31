using SimplePod.Core.Presentation;
using SimplePod.Core.Storage;

namespace SimplePod.App.Pages;

public partial class EpisodePage : ContentPage
{
    private readonly PodcastStore store;
    private Episode episode;

    public EpisodePage(Episode episode, Show show, PodcastStore store)
    {
        this.episode = episode;
        this.store = store;
        InitializeComponent();
        ShowTitle.Text = show.Title;
        EpisodeTitle.Text = episode.Title;
        Notes.Text = EpisodeText.PlainText(episode.Description);
        ShowStatus();
    }

    private void ShowStatus()
    {
        Details.Text = EpisodeText.Details(episode);
        PlayedButton.Text = episode.Status.State == PlayState.Played ? "Mark as unplayed" : "Mark as played";
    }

    private void OnPlayedClicked(object? sender, EventArgs e)
    {
        var status = episode.Status.State == PlayState.Played ? PlayStatus.Unplayed : PlayStatus.Played;
        store.SetPlayStatus(episode.ShowId, episode.Guid, status);
        episode = episode with { Status = status };
        ShowStatus();
    }
}
