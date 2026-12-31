using SimplePod.Core.Library;
using SimplePod.Core.Storage;

namespace SimplePod.App.Pages;

public partial class LibraryPage : ContentPage
{
    private const double MinimumColumnWidth = 360;

    private readonly PodcastLibrary library;
    private readonly PodcastStore store;
    private bool refreshedOnStart;

    public LibraryPage(PodcastLibrary library, PodcastStore store)
    {
        this.library = library;
        this.store = store;
        InitializeComponent();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await LoadAsync();
        if (!refreshedOnStart)
        {
            refreshedOnStart = true;
            await RefreshAsync(reportFailures: false);
        }
    }

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        if (width > 0)
        {
            ShowsLayout.Span = Math.Max(1, (int)(width / MinimumColumnWidth));
        }
    }

    private async Task LoadAsync() => Shows.ItemsSource = await Task.Run(store.GetShows);

    private async Task RefreshAsync(bool reportFailures)
    {
        var failures = await Task.Run(() => library.RefreshAllAsync());
        await LoadAsync();
        if (reportFailures && failures.Count > 0)
        {
            await DisplayAlertAsync("Some podcasts couldn't be updated",
                string.Join("\n\n", failures.Select(f => $"{f.Show.Title}\n{f.Message}")), "OK");
        }
    }

    private async void OnRefreshing(object? sender, EventArgs e)
    {
        try
        {
            await RefreshAsync(reportFailures: true);
        }
        finally
        {
            Refresher.IsRefreshing = false;
        }
    }

    private async void OnAddClicked(object? sender, EventArgs e)
    {
        var address = await DisplayPromptAsync("Add a podcast", "Enter its feed address", "Add",
            placeholder: "https://example.com/feed", keyboard: Keyboard.Url);
        if (string.IsNullOrWhiteSpace(address))
        {
            return;
        }

        try
        {
            await Task.Run(() => library.SubscribeAsync(address));
            await LoadAsync();
        }
        catch (FeedUnavailableException error)
        {
            await DisplayAlertAsync("Couldn't add the podcast", error.Message, "OK");
        }
    }

    private async void OnShowSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (e.CurrentSelection.FirstOrDefault() is Show show)
        {
            Shows.SelectedItem = null;
            await Navigation.PushAsync(new ShowPage(show, library, store));
        }
    }
}
