using SimplePod.Core.Feeds;
using SimplePod.Core.Playback;
using SimplePod.Core.Storage;

namespace SimplePod.Core.Tests.Playback;

public sealed class PlaybackQueueTests : IDisposable
{
    private readonly TempDatabase database = new();
    private readonly PodcastStore store;
    private readonly PlaybackQueue queue;
    private readonly Episode a1, a2, a3, b1;

    public PlaybackQueueTests()
    {
        store = new PodcastStore(database.FilePath);
        queue = new PlaybackQueue(store);
        var a = Save("a", 3);
        (a3, a2, a1) = (a[0], a[1], a[2]);
        b1 = Save("b", 1)[0];
    }

    public void Dispose() => database.Dispose();

    private IReadOnlyList<Episode> Save(string show, int count)
    {
        var episodes = Enumerable.Range(1, count).Select(i => new ParsedEpisode($"{show}{i}", $"{show}{i}", null,
            new DateTimeOffset(2024, 1, i, 0, 0, 0, TimeSpan.Zero), null, $"https://example.com/{show}{i}.mp3")).ToList();
        return store.GetEpisodes(store.SaveFeed($"https://example.com/{show}", new ParsedFeed(show, null, null, null, episodes)).Id);
    }

    private static IEnumerable<string> Guids(PlaybackQueue queue) => queue.Items.Select(e => e.Guid);

    [Fact]
    public void QueueComesFirst()
    {
        queue.Add(b1);
        queue.Add(a3);

        Assert.Equal("b1", queue.OnEnded(a1).Episode?.Guid);
    }

    [Fact]
    public void EmptyQueueCuesNextNewerEpisodeOfTheShow()
    {
        Assert.Equal("a2", queue.OnEnded(a1).Episode?.Guid);
    }

    [Fact]
    public void NothingIsCuedWhenTheNextNewerEpisodeIsPlayed()
    {
        queue.Autoplay = true;
        store.SetPlayStatus(a2.ShowId, a2.Guid, PlayStatus.Played);

        Assert.Equal(new NextUp(null, false), queue.OnEnded(a1));
    }

    [Fact]
    public void PartiallyPlayedNextNewerEpisodeIsCued()
    {
        store.SetPlayStatus(a2.ShowId, a2.Guid, PlayStatus.PartiallyPlayed(TimeSpan.FromMinutes(5)));

        Assert.Equal("a2", queue.OnEnded(a1).Episode?.Guid);
    }

    [Fact]
    public void QueuedEpisodeIsCuedEvenIfPlayed()
    {
        store.SetPlayStatus(b1.ShowId, b1.Guid, PlayStatus.Played);
        queue.Add(b1);

        Assert.Equal("b1", queue.OnEnded(a1).Episode?.Guid);
    }

    [Fact]
    public void NothingIsCuedAfterTheNewestEpisode()
    {
        queue.Autoplay = true;

        Assert.Equal(new NextUp(null, false), queue.OnEnded(a3));
    }

    [Fact]
    public void NothingIsCuedAfterAnUndatedEpisode()
    {
        var show = store.SaveFeed("https://example.com/c", new ParsedFeed("c", null, null, null,
            [new("c1", "c1", null, null, null, "https://example.com/c1.mp3"), new("c2", "c2", null, null, null, "https://example.com/c2.mp3")]));

        Assert.Null(queue.OnEnded(store.GetEpisodes(show.Id)[0]).Episode);
    }

    [Fact]
    public void AutoplayIsOffByDefaultEvenWithAQueue()
    {
        queue.Add(b1);

        Assert.False(queue.Autoplay);
        Assert.False(queue.OnEnded(a1).StartAutomatically);
    }

    [Fact]
    public void AutoplayStartsTheCuedEpisode()
    {
        queue.Autoplay = true;

        Assert.True(queue.OnEnded(a1).StartAutomatically);

        queue.Autoplay = false;

        Assert.False(queue.OnEnded(a1).StartAutomatically);
    }

    [Fact]
    public void EndedEpisodeIsPlayedAndLeavesTheQueue()
    {
        queue.Add(a1);
        queue.Add(b1);

        queue.OnEnded(a1);

        Assert.Equal(PlayStatus.Played, store.GetPlayStatus(a1.ShowId, a1.Guid));
        Assert.Equal(["b1"], Guids(queue));
    }

    [Fact]
    public void CuedEpisodeStaysQueuedUntilItStarts()
    {
        queue.Add(b1);
        queue.OnEnded(a1);

        Assert.Equal(["b1"], Guids(queue));

        queue.OnStarted(b1);

        Assert.Empty(queue.Items);
        Assert.Equal("b1", queue.LastEpisode?.Guid);
    }

    [Fact]
    public void AddMovesAnEpisodeThatIsAlreadyQueued()
    {
        queue.Add(a1);
        queue.Add(a2);
        queue.Add(a1);

        Assert.Equal(["a2", "a1"], Guids(queue));

        queue.AddFirst(a1);

        Assert.Equal(["a1", "a2"], Guids(queue));
    }

    [Theory]
    [InlineData(0, "a3,a1,a2")]
    [InlineData(1, "a1,a3,a2")]
    [InlineData(99, "a1,a2,a3")]
    [InlineData(-1, "a3,a1,a2")]
    public void Reorders(int index, string expected)
    {
        queue.Add(a1);
        queue.Add(a2);
        queue.Add(a3);

        queue.Move(a3, index);

        Assert.Equal(expected.Split(','), Guids(queue));
    }

    [Fact]
    public void MovingAnEpisodeThatIsNotQueuedDoesNothing()
    {
        queue.Add(a1);

        queue.Move(b1, 0);

        Assert.Equal(["a1"], Guids(queue));
    }

    [Fact]
    public void Removes()
    {
        queue.Add(a1);
        queue.Add(a2);

        queue.Remove(a1);

        Assert.Equal(["a2"], Guids(queue));
    }

    [Fact]
    public void SurvivesARestart()
    {
        queue.Add(b1);
        queue.Add(a3);
        queue.Autoplay = true;
        queue.OnStarted(a1);

        var restarted = new PlaybackQueue(new PodcastStore(database.FilePath));

        Assert.Equal(["b1", "a3"], Guids(restarted));
        Assert.True(restarted.Autoplay);
        Assert.Equal("a1", restarted.LastEpisode?.Guid);
        Assert.Equal("b1", restarted.PeekNext()?.Guid);
    }

    [Fact]
    public void NothingIsNextBeforeAnythingIsPlayed()
    {
        Assert.Null(queue.LastEpisode);
        Assert.Null(queue.PeekNext());
    }

    [Fact]
    public void UnsubscribingRemovesQueuedEpisodes()
    {
        queue.Add(a1);
        queue.Add(b1);
        queue.OnStarted(a2);

        store.DeleteShow(a1.ShowId);

        Assert.Equal(["b1"], Guids(queue));
        Assert.Null(queue.LastEpisode);
    }
}
