using SimplePod.Core.Feeds;
using SimplePod.Core.Storage;

namespace SimplePod.Core.Tests.Storage;

public sealed class PodcastStoreTests : IDisposable
{
    private const string FeedUrl = "https://example.com/feed.xml";

    private readonly TempDatabase database = new();
    private readonly PodcastStore store;

    public PodcastStoreTests() => store = new PodcastStore(database.FilePath);

    public void Dispose() => database.Dispose();

    private static ParsedEpisode Episode(string guid, int day = 1, string? title = null) => new(
        guid, title ?? $"Episode {guid}", "Notes", new DateTimeOffset(2024, 1, day, 0, 0, 0, TimeSpan.Zero),
        TimeSpan.FromMinutes(30), $"https://example.com/{guid}.mp3");

    private static ParsedFeed Feed(string title, params ParsedEpisode[] episodes) =>
        new(title, "Author", "About", "https://example.com/art.jpg", episodes);

    [Fact]
    public void SavesAndReadsShowAndEpisodes()
    {
        var show = store.SaveFeed(FeedUrl, Feed("Show", Episode("a")));

        Assert.Equal(new Show(show.Id, FeedUrl, "Show", "Author", "About", "https://example.com/art.jpg", 1), show);
        Assert.Equal(show, Assert.Single(store.GetShows()));
        Assert.Equal(show, store.FindShow(FeedUrl));
        var episode = Assert.Single(store.GetEpisodes(show.Id));
        Assert.Equal(new Episode(episode.Id, show.Id, "a", "Episode a", "Notes",
            new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero), TimeSpan.FromMinutes(30),
            "https://example.com/a.mp3", true, PlayStatus.Unplayed), episode);
    }

    [Fact]
    public void KeepsMissingOptionalValuesNull()
    {
        var show = store.SaveFeed(FeedUrl, new ParsedFeed("Show", null, null, null,
            [new ParsedEpisode("a", "A", null, null, null, "https://example.com/a.mp3")]));

        Assert.Null(show.Author);
        var episode = Assert.Single(store.GetEpisodes(show.Id));
        Assert.Null(episode.Description);
        Assert.Null(episode.PublishedAt);
        Assert.Null(episode.Duration);
    }

    [Fact]
    public void SavingAgainUpdatesWithoutDuplicating()
    {
        var first = store.SaveFeed(FeedUrl, Feed("Old", Episode("a", title: "Old")));
        var episodeId = store.GetEpisodes(first.Id).Single().Id;

        var second = store.SaveFeed(FeedUrl, Feed("New", Episode("a", title: "New")));

        Assert.Equal(first.Id, second.Id);
        Assert.Equal("New", Assert.Single(store.GetShows()).Title);
        var episode = Assert.Single(store.GetEpisodes(first.Id));
        Assert.Equal("New", episode.Title);
        Assert.Equal(episodeId, episode.Id);
    }

    [Fact]
    public void SameGuidInDifferentShowsIsSeparate()
    {
        var one = store.SaveFeed("https://example.com/1", Feed("One", Episode("a")));
        var two = store.SaveFeed("https://example.com/2", Feed("Two", Episode("a")));

        store.SetPlayStatus(one.Id, "a", PlayStatus.Played);

        Assert.Equal(PlayStatus.Played, store.GetPlayStatus(one.Id, "a"));
        Assert.Equal(PlayStatus.Unplayed, store.GetPlayStatus(two.Id, "a"));
    }

    [Fact]
    public void EpisodesAreNewestFirstWithUndatedLast()
    {
        var show = store.SaveFeed(FeedUrl, Feed("Show",
            Episode("undated") with { PublishedAt = null }, Episode("old", 1), Episode("new", 3), Episode("mid", 2)));

        Assert.Equal(["new", "mid", "old", "undated"], store.GetEpisodes(show.Id).Select(e => e.Guid));
    }

    [Fact]
    public void PlayStatusRoundTripsAndSurvivesReopening()
    {
        var show = store.SaveFeed(FeedUrl, Feed("Show", Episode("a"), Episode("b"), Episode("c")));
        store.SetPlayStatus(show.Id, "a", PlayStatus.Played);
        store.SetPlayStatus(show.Id, "b", PlayStatus.PartiallyPlayed(TimeSpan.FromSeconds(12.5)));

        var reopened = new PodcastStore(database.FilePath);

        Assert.Equal(PlayStatus.Played, reopened.GetPlayStatus(show.Id, "a"));
        Assert.Equal(PlayStatus.PartiallyPlayed(TimeSpan.FromSeconds(12.5)), reopened.GetPlayStatus(show.Id, "b"));
        Assert.Equal(PlayStatus.Unplayed, reopened.GetPlayStatus(show.Id, "c"));
        Assert.Equal(1, reopened.GetShows().Single().UnplayedCount);
    }

    [Fact]
    public void RefreshKeepsPlayStatus()
    {
        var show = store.SaveFeed(FeedUrl, Feed("Show", Episode("a")));
        store.SetPlayStatus(show.Id, "a", PlayStatus.Played);

        store.SaveFeed(FeedUrl, Feed("Show", Episode("a", title: "Renamed")));

        Assert.Equal(PlayStatus.Played, store.GetEpisodes(show.Id).Single().Status);
    }

    [Fact]
    public void EpisodeThatLeavesTheFeedKeepsPlayStatus()
    {
        var show = store.SaveFeed(FeedUrl, Feed("Show", Episode("a"), Episode("b", 2)));
        store.SetPlayStatus(show.Id, "a", PlayStatus.Played);

        store.SaveFeed(FeedUrl, Feed("Show", Episode("b", 2)));

        var gone = store.GetEpisodes(show.Id).Single(e => e.Guid == "a");
        Assert.False(gone.InFeed);
        Assert.Equal(PlayStatus.Played, gone.Status);
    }

    [Fact]
    public void StatusForUnknownEpisodeIsKeptAndAppliedWhenItAppears()
    {
        var show = store.SaveFeed(FeedUrl, Feed("Show"));
        store.SetPlayStatus(show.Id, "later", PlayStatus.Played);

        Assert.Empty(store.GetEpisodes(show.Id));
        Assert.Equal(PlayStatus.Played, store.GetPlayStatus(show.Id, "later"));
        Assert.Null(store.GetPlayStatus(show.Id, "never"));

        store.SaveFeed(FeedUrl, Feed("Show", Episode("later")));

        Assert.Equal(PlayStatus.Played, store.GetEpisodes(show.Id).Single().Status);
    }

    [Fact]
    public void DeletingAShowRemovesOnlyItsEpisodes()
    {
        var one = store.SaveFeed("https://example.com/1", Feed("One", Episode("a")));
        var two = store.SaveFeed("https://example.com/2", Feed("Two", Episode("a")));

        store.DeleteShow(one.Id);

        Assert.Equal(two.Id, Assert.Single(store.GetShows()).Id);
        Assert.Empty(store.GetEpisodes(one.Id));
        Assert.Single(store.GetEpisodes(two.Id));
    }

    [Fact]
    public void FailedSaveLeavesNothingBehind()
    {
        var bad = Episode("b") with { Guid = null! };

        Assert.ThrowsAny<Exception>(() => store.SaveFeed(FeedUrl, Feed("Show", Episode("a"), bad)));

        Assert.Empty(store.GetShows());
    }

    [Fact]
    public void PartiallyPlayedNeedsAPosition()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PlayStatus.PartiallyPlayed(TimeSpan.Zero));
    }

    [Fact]
    public void UpgradesAVersion1LibraryWithoutLosingData()
    {
        var show = store.SaveFeed(FeedUrl, Feed("Show", Episode("a")));
        store.SetPlayStatus(show.Id, "a", PlayStatus.Played);
        database.Execute("DROP TABLE queue; DROP TABLE settings; PRAGMA user_version = 1");

        var upgraded = new PodcastStore(database.FilePath);

        Assert.Equal(PlayStatus.Played, upgraded.GetEpisodes(show.Id).Single().Status);
        Assert.Empty(upgraded.GetQueue());
        Assert.Null(upgraded.GetSetting("anything"));
    }

    [Fact]
    public void RefusesALibraryFromANewerVersion()
    {
        database.Execute($"PRAGMA user_version = {PodcastStore.SchemaVersion + 1}");

        Assert.Throws<InvalidOperationException>(() => new PodcastStore(database.FilePath));
    }
}
