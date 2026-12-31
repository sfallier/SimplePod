using SimplePod.Core.Feeds;

namespace SimplePod.Core.Storage;

public enum PlayState
{
    Unplayed = 0,
    PartiallyPlayed = 1,
    Played = 2
}

public sealed record PlayStatus
{
    public static readonly PlayStatus Unplayed = new(PlayState.Unplayed, TimeSpan.Zero);
    public static readonly PlayStatus Played = new(PlayState.Played, TimeSpan.Zero);

    private PlayStatus(PlayState state, TimeSpan position)
    {
        State = state;
        Position = position;
    }

    public PlayState State { get; }

    public TimeSpan Position { get; }

    public static PlayStatus PartiallyPlayed(TimeSpan position)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(position, TimeSpan.Zero);
        return new PlayStatus(PlayState.PartiallyPlayed, position);
    }
}

public sealed record EpisodeStatus(string Guid, PlayStatus Status);

/// <param name="Title">Used when the feed is missing and the show is new.</param>
public sealed record ShowImport(string FeedUrl, string Title, ParsedFeed? Feed, IReadOnlyList<EpisodeStatus> Statuses);

public sealed record Show(
    long Id,
    string FeedUrl,
    string Title,
    string? Author,
    string? Description,
    string? ArtworkUrl,
    int UnplayedCount);

public sealed record Episode(
    long Id,
    long ShowId,
    string Guid,
    string Title,
    string? Description,
    DateTimeOffset? PublishedAt,
    TimeSpan? Duration,
    string AudioUrl,
    bool InFeed,
    PlayStatus Status);
