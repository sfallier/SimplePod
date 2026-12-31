namespace SimplePod.Core.Feeds;

public sealed record ParsedFeed(
    string Title,
    string? Author,
    string? Description,
    string? ArtworkUrl,
    IReadOnlyList<ParsedEpisode> Episodes);

public sealed record ParsedEpisode(
    string Guid,
    string Title,
    string? Description,
    DateTimeOffset? PublishedAt,
    TimeSpan? Duration,
    string AudioUrl);

public sealed class FeedParseException(string message, Exception? innerException = null)
    : Exception(message, innerException);
