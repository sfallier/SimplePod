using SimplePod.Core.Storage;

namespace SimplePod.Core.Import;

/// <summary>What an Apple Podcasts file contains, before anything is downloaded or saved.</summary>
/// <param name="SkippedShows">Followed shows that have no feed address.</param>
public sealed record AppleExport(IReadOnlyList<ExportedShow> Shows, IReadOnlyList<string> SkippedShows);

/// <param name="FeedUrls">Addresses to try, best first.</param>
public sealed record ExportedShow(string Title, IReadOnlyList<string> FeedUrls, IReadOnlyList<ExportedEpisode> Episodes);

public sealed record ExportedEpisode(string Guid, string? Title, DateTimeOffset? PublishedAt, PlayStatus Status);

public sealed class AppleExportException(string message, Exception? innerException = null)
    : Exception(message, innerException);
