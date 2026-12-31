using System.Collections.ObjectModel;
using SimplePod.Core.Library;
using SimplePod.Core.Presentation;
using SimplePod.Core.Storage;

namespace SimplePod.App.Pages;

public partial class ShowPage : ContentPage
{
    private readonly Show show;
    private readonly PodcastLibrary library;
    private readonly PodcastStore store;
    private ObservableCollection<EpisodeRow>? rows;
    private int openedIndex = -1;

    public ShowPage(Show show, PodcastLibrary library, PodcastStore store)
    {
        this.show = show;
        this.library = library;
        this.store = store;
        InitializeComponent();
        Title = show.Title;
        ShowTitle.Text = show.Title;
        Author.Text = show.Author;
        Description.Text = EpisodeText.PlainText(show.Description);
        Artwork.Source = show.ArtworkUrl;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (rows == null)
        {
            rows = new(await Task.Run(() => store.GetEpisodes(show.Id).Select(e => new EpisodeRow(e)).ToList()));
            Episodes.ItemsSource = rows;
        }
        else if (openedIndex >= 0)
        {
            // Update only the episode that was open, so the list keeps its place.
            if (store.FindEpisode(rows[openedIndex].Episode.Id) is { } episode)
            {
                rows[openedIndex] = new EpisodeRow(episode);
            }

            openedIndex = -1;
        }
    }

    private async void OnEpisodeSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (e.CurrentSelection.FirstOrDefault() is EpisodeRow row)
        {
            Episodes.SelectedItem = null;
            openedIndex = rows!.IndexOf(row);
            await Navigation.PushAsync(new EpisodePage(row.Episode, show, store));
        }
    }

    private async void OnRemoveClicked(object? sender, EventArgs e)
    {
        if (await DisplayAlertAsync($"Remove {show.Title}?", "Its played history will be deleted too.", "Remove", "Cancel"))
        {
            await Task.Run(() => library.Unsubscribe(show.Id));
            await Navigation.PopAsync();
        }
    }
}
