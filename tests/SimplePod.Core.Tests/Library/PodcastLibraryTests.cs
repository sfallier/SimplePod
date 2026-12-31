using System.Collections.Concurrent;
using System.Net;
using SimplePod.Core.Library;
using SimplePod.Core.Storage;

namespace SimplePod.Core.Tests.Library;

public sealed class PodcastLibraryTests : IDisposable
{
    private const string Url = "https://example.com/feed";

    private readonly TempDatabase database = new();
    private readonly FakeServer server = new();
    private readonly PodcastStore store;
    private readonly PodcastLibrary library;

    public PodcastLibraryTests()
    {
        store = new PodcastStore(database.FilePath);
        library = new PodcastLibrary(new HttpClient(server), store);
    }

    public void Dispose() => database.Dispose();

    private static string Feed(string title, params string[] guids) =>
        $"<rss><channel><title>{title}</title>" + string.Concat(guids.Select(g =>
            $"<item><title>{g}</title><guid>{g}</guid><enclosure url=\"https://example.com/{g}.mp3\" type=\"audio/mpeg\"/></item>")) +
        "</channel></rss>";

    [Fact]
    public async Task SubscribingSavesTheFeed()
    {
        server.Pages[Url] = Feed("Show", "a", "b");

        var show = await library.SubscribeAsync($"  {Url} ");

        Assert.Equal("Show", show.Title);
        Assert.Equal(Url, Assert.Single(store.GetShows()).FeedUrl);
        Assert.Equal(2, store.GetEpisodes(show.Id).Count);
        Assert.NotEmpty(server.UserAgents);
        Assert.All(server.UserAgents, Assert.NotEmpty);
    }

    [Theory]
    [InlineData("example.com/feed")]
    [InlineData("feed://example.com/feed")]
    public async Task SubscribingCompletesTheAddress(string input)
    {
        server.Pages[Url] = Feed("Show");

        Assert.Equal(Url, (await library.SubscribeAsync(input)).FeedUrl);
    }

    [Fact]
    public async Task SubscribingTwiceKeepsOneShow()
    {
        server.Pages[Url] = Feed("Show", "a");

        await library.SubscribeAsync(Url);
        await library.SubscribeAsync(Url);

        Assert.Single(store.GetShows());
    }

    [Theory]
    [InlineData("")]
    [InlineData("ftp://example.com/feed")]
    [InlineData("https://example.com/missing")]
    [InlineData("https://example.com/webpage")]
    [InlineData("https://offline.example.com/")]
    [InlineData("https://slow.example.com/")]
    public async Task FailedSubscribeSavesNothing(string url)
    {
        server.Pages["https://example.com/webpage"] = "<html></html>";

        await Assert.ThrowsAsync<FeedUnavailableException>(() => library.SubscribeAsync(url));

        Assert.Empty(store.GetShows());
    }

    [Fact]
    public async Task RefreshAddsAndUpdatesWithoutLosingPlayStatus()
    {
        server.Pages[Url] = Feed("Old", "leaves", "stays");
        var show = await library.SubscribeAsync(Url);
        store.SetPlayStatus(show.Id, "leaves", PlayStatus.Played);
        store.SetPlayStatus(show.Id, "stays", PlayStatus.PartiallyPlayed(TimeSpan.FromSeconds(5)));
        server.Pages[Url] = Feed("New", "stays", "added");

        Assert.Empty(await library.RefreshAllAsync());

        Assert.Equal("New", store.GetShows().Single().Title);
        Assert.Equal(PlayStatus.Played, store.GetPlayStatus(show.Id, "leaves"));
        Assert.Equal(PlayStatus.PartiallyPlayed(TimeSpan.FromSeconds(5)), store.GetPlayStatus(show.Id, "stays"));
        Assert.Equal(PlayStatus.Unplayed, store.GetPlayStatus(show.Id, "added"));
    }

    [Fact]
    public async Task OneFailureDoesNotStopTheOthers()
    {
        for (var i = 0; i < 10; i++)
        {
            server.Pages[$"{Url}{i}"] = Feed($"Show {i}", "a");
            await library.SubscribeAsync($"{Url}{i}");
            server.Pages[$"{Url}{i}"] = Feed($"Show {i}", "a", "b");
        }

        server.Pages.TryRemove($"{Url}3", out _);

        var failure = Assert.Single(await library.RefreshAllAsync());

        Assert.Equal("Show 3", failure.Show.Title);
        Assert.Contains("404", failure.Message);
        Assert.All(store.GetShows(), s => Assert.Equal(s.Title == "Show 3" ? 1 : 2, store.GetEpisodes(s.Id).Count));
    }

    [Fact]
    public async Task ShowRemovedDuringRefreshStaysRemoved()
    {
        server.Pages[Url] = Feed("Show", "a");
        var show = await library.SubscribeAsync(Url);
        server.OnRequest = () => library.Unsubscribe(show.Id);

        await library.RefreshAllAsync();

        Assert.Empty(store.GetShows());
    }

    [Fact]
    public async Task CancellingRefreshIsNotReportedAsAFailure()
    {
        server.Pages[Url] = Feed("Show");
        await library.SubscribeAsync(Url);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => library.RefreshAllAsync(new CancellationToken(true)));
    }

    [Fact]
    public async Task UnsubscribingRemovesTheShow()
    {
        server.Pages[Url] = Feed("Show", "a");
        var show = await library.SubscribeAsync(Url);

        library.Unsubscribe(show.Id);

        Assert.Empty(store.GetShows());
    }

    private sealed class FakeServer : HttpMessageHandler
    {
        public ConcurrentDictionary<string, string> Pages { get; } = new();

        public ConcurrentBag<string> UserAgents { get; } = [];

        public Action? OnRequest { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            UserAgents.Add(request.Headers.UserAgent.ToString());
            OnRequest?.Invoke();
            return request.RequestUri!.Host switch
            {
                "offline.example.com" => throw new HttpRequestException("offline"),
                "slow.example.com" => throw new TaskCanceledException("timeout"),
                _ => Task.FromResult(Pages.TryGetValue(request.RequestUri.AbsoluteUri, out var page)
                    ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(page) }
                    : new HttpResponseMessage(HttpStatusCode.NotFound))
            };
        }
    }
}
