using System.Net;
using SimplePod.Core.Import;
using SimplePod.Core.Library;
using SimplePod.Core.Storage;

namespace SimplePod.Core.Tests.Import;

public sealed class AppleImporterTests : IDisposable
{
    private const string Url = "https://example.com/feed";
    private const string OldUrl = "http://example.com/old";

    private static readonly DateTimeOffset Date = new(2024, 3, 5, 10, 0, 0, TimeSpan.Zero);

    private readonly TempDatabase database = new();
    private readonly Dictionary<string, string> pages = [];
    private readonly PodcastStore store;
    private readonly AppleImporter importer;

    public AppleImporterTests()
    {
        store = new PodcastStore(database.FilePath);
        importer = new AppleImporter(new PodcastLibrary(new HttpClient(new Handler(pages)), store), store);
        pages[Url] = Feed("a", "b", "c");
    }

    public void Dispose() => database.Dispose();

    private static string Feed(params string[] guids) =>
        "<rss><channel><title>Show</title>" + string.Concat(guids.Select(g =>
            $"<item><title>Title {g}</title><guid>{g}</guid><pubDate>05 Mar 2024 10:00:00 GMT</pubDate>" +
            $"<enclosure url=\"https://example.com/{g}.mp3\" type=\"audio/mpeg\"/></item>")) + "</channel></rss>";

    private static ExportedEpisode Exported(string guid, PlayStatus status, string? title = null, DateTimeOffset? date = null) =>
        new(guid, title, date, status);

    private static AppleExport Export(params ExportedEpisode[] episodes) =>
        new([new ExportedShow("Exported title", [Url, OldUrl], episodes)], []);

    private async Task<PlannedShow> ImportAsync(AppleExport export)
    {
        var plan = await importer.PrepareAsync(export);
        importer.Apply(plan);
        return plan.Shows.Single();
    }

    private PlayStatus? StatusOf(string guid) => store.GetPlayStatus(store.GetShows().Single().Id, guid);

    [Fact]
    public async Task ImportsShowsAndMatchesByGuid()
    {
        var partial = PlayStatus.PartiallyPlayed(TimeSpan.FromSeconds(30));

        var show = await ImportAsync(Export(Exported("a", PlayStatus.Played), Exported("b", partial), Exported("c", PlayStatus.Unplayed)));

        Assert.Equal(3, show.MatchedCount);
        Assert.Empty(show.Unmatched);
        Assert.Equal("Show", store.GetShows().Single().Title);
        Assert.Equal(PlayStatus.Played, StatusOf("a"));
        Assert.Equal(partial, StatusOf("b"));
        Assert.Equal(PlayStatus.Unplayed, StatusOf("c"));
    }

    [Fact]
    public async Task PreparingSavesNothing()
    {
        var progress = new List<int>();

        await importer.PrepareAsync(Export(Exported("a", PlayStatus.Played)), new SyncProgress(progress.Add));

        Assert.Equal([1], progress);
        Assert.Empty(store.GetShows());
    }

    [Fact]
    public async Task FallsBackToTitleAndDate()
    {
        var show = await ImportAsync(Export(Exported("changed", PlayStatus.Played, "title A", Date.AddHours(2))));

        Assert.Equal(1, show.MatchedCount);
        Assert.Equal(PlayStatus.Played, StatusOf("a"));
        Assert.Null(StatusOf("changed"));
    }

    [Fact]
    public async Task DoesNotMatchTheSameTitleOnAnotherDate()
    {
        var show = await ImportAsync(Export(Exported("changed", PlayStatus.Played, "Title a", Date.AddDays(7))));

        Assert.Equal(0, show.MatchedCount);
        Assert.Equal(PlayStatus.Unplayed, StatusOf("a"));
    }

    [Fact]
    public async Task DoesNotGuessBetweenIdenticalTitles()
    {
        pages[Url] = Feed("a", "b").Replace("Title b", "Title a");

        var show = await ImportAsync(Export(Exported("changed", PlayStatus.Played, "Title a", Date)));

        Assert.Equal("changed", Assert.Single(show.Unmatched).Guid);
    }

    [Fact]
    public async Task KeepsPlayedStatusThatIsNotInTheFeed()
    {
        var show = await ImportAsync(Export(Exported("gone", PlayStatus.Played), Exported("gone-unplayed", PlayStatus.Unplayed)));

        Assert.Equal("gone", Assert.Single(show.Unmatched).Guid);
        Assert.Equal(1, show.SkippedCount);
        Assert.Equal(PlayStatus.Played, StatusOf("gone"));
        Assert.Null(StatusOf("gone-unplayed"));
    }

    [Fact]
    public async Task ImportingTwiceChangesNothing()
    {
        var export = Export(Exported("a", PlayStatus.Played), Exported("gone", PlayStatus.Played),
            Exported("b", PlayStatus.PartiallyPlayed(TimeSpan.FromSeconds(30))));
        await ImportAsync(export);
        var shows = store.GetShows();
        var episodes = store.GetEpisodes(shows[0].Id);

        await ImportAsync(export);

        Assert.Equal(shows, store.GetShows());
        Assert.Equal(episodes, store.GetEpisodes(shows[0].Id));
        Assert.Equal(PlayStatus.Played, StatusOf("gone"));
    }

    [Fact]
    public async Task ImportingAgainDoesNotUndoLaterListening()
    {
        var export = Export(Exported("a", PlayStatus.Unplayed),
            Exported("b", PlayStatus.PartiallyPlayed(TimeSpan.FromSeconds(30))),
            Exported("c", PlayStatus.PartiallyPlayed(TimeSpan.FromSeconds(30))));
        await ImportAsync(export);
        var id = store.GetShows().Single().Id;
        var further = PlayStatus.PartiallyPlayed(TimeSpan.FromSeconds(90));
        store.SetPlayStatus(id, "a", PlayStatus.Played);
        store.SetPlayStatus(id, "b", PlayStatus.Played);
        store.SetPlayStatus(id, "c", further);

        await ImportAsync(export);

        Assert.Equal(PlayStatus.Played, StatusOf("a"));
        Assert.Equal(PlayStatus.Played, StatusOf("b"));
        Assert.Equal(further, StatusOf("c"));
    }

    [Fact]
    public async Task UsesTheOldAddressWhenTheNewOneFails()
    {
        pages[OldUrl] = pages[Url];
        pages.Remove(Url);

        var show = await ImportAsync(Export(Exported("a", PlayStatus.Played)));

        Assert.Null(show.Error);
        Assert.Equal(OldUrl, store.GetShows().Single().FeedUrl);
    }

    [Fact]
    public async Task DoesNotDuplicateAShowSavedUnderItsOldAddress()
    {
        store.SaveFeed(OldUrl, new("Existing", null, null, null, []));

        await ImportAsync(Export(Exported("a", PlayStatus.Played)));

        Assert.Equal(OldUrl, store.GetShows().Single().FeedUrl);
        Assert.Equal(PlayStatus.Played, StatusOf("a"));
    }

    [Fact]
    public async Task KeepsAShowWhoseFeedIsDown()
    {
        pages.Clear();

        var show = await ImportAsync(Export(Exported("a", PlayStatus.Played)));

        Assert.NotNull(show.Error);
        Assert.Equal("Exported title", store.GetShows().Single().Title);
        Assert.Equal(PlayStatus.Played, StatusOf("a"));
    }

    [Fact]
    public async Task AFeedThatIsDownDoesNotEraseAnExistingShow()
    {
        await ImportAsync(Export(Exported("a", PlayStatus.Played)));
        pages.Clear();

        await ImportAsync(Export(Exported("b", PlayStatus.Played)));

        var show = store.GetShows().Single();
        Assert.Equal("Show", show.Title);
        Assert.All(store.GetEpisodes(show.Id), e => Assert.True(e.InFeed));
        Assert.Equal(PlayStatus.Played, StatusOf("b"));
    }

    [Fact]
    public async Task AFailedImportSavesNothing()
    {
        var plan = await importer.PrepareAsync(Export(Exported("a", PlayStatus.Played)));
        var broken = plan.Shows[0] with { FeedUrl = "https://example.com/2", Statuses = [new(null!, PlayStatus.Played)] };

        Assert.ThrowsAny<Exception>(() => importer.Apply(plan with { Shows = [plan.Shows[0], broken] }));

        Assert.Empty(store.GetShows());
    }

    private sealed class SyncProgress(Action<int> report) : IProgress<int>
    {
        public void Report(int value) => report(value);
    }

    private sealed class Handler(Dictionary<string, string> pages) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(pages.TryGetValue(request.RequestUri!.AbsoluteUri, out var page)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(page) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
    }
}
