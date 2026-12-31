using SimplePod.Core.Feeds;
using SimplePod.Core.Library;
using SimplePod.Core.Storage;

namespace SimplePod.Core.Import;

public sealed record ImportPlan(IReadOnlyList<PlannedShow> Shows, IReadOnlyList<string> SkippedShows);

/// <param name="Feed">Null when the feed couldn't be downloaded. The show is still imported and can be refreshed later.</param>
/// <param name="Statuses">Played status to save, by the GUID used in the feed.</param>
/// <param name="MatchedCount">Exported episodes found in the feed.</param>
/// <param name="Unmatched">Played episodes that aren't in the feed. Their status is kept.</param>
/// <param name="SkippedCount">Unplayed episodes that aren't in the feed, so there is nothing to keep.</param>
public sealed record PlannedShow(
    string Title,
    string FeedUrl,
    ParsedFeed? Feed,
    string? Error,
    IReadOnlyList<EpisodeStatus> Statuses,
    int MatchedCount,
    IReadOnlyList<ExportedEpisode> Unmatched,
    int SkippedCount);

public sealed class AppleImporter(PodcastLibrary library, PodcastStore store)
{
    private const int MaxParallelDownloads = 6;

    /// <summary>Downloads the feeds and matches episodes. Saves nothing.</summary>
    /// <param name="progress">Receives the number of shows finished.</param>
    public async Task<ImportPlan> PrepareAsync(
        AppleExport export, IProgress<int>? progress = null, CancellationToken cancellationToken = default)
    {
        var planned = new PlannedShow[export.Shows.Count];
        var finished = 0;
        var options = new ParallelOptions
        {
            MaxDegreeOfParallelism = MaxParallelDownloads,
            CancellationToken = cancellationToken
        };
        await Parallel.ForEachAsync(Enumerable.Range(0, planned.Length), options, async (i, token) =>
        {
            planned[i] = await PlanAsync(export.Shows[i], token).ConfigureAwait(false);
            progress?.Report(Interlocked.Increment(ref finished));
        }).ConfigureAwait(false);

        return new ImportPlan(planned, export.SkippedShows);
    }

    /// <summary>Saves the whole plan, or nothing if it fails.</summary>
    public void Apply(ImportPlan plan) =>
        store.SaveImport(plan.Shows.Select(s => new ShowImport(s.FeedUrl, s.Title, s.Feed, s.Statuses)).ToList());

    private async Task<PlannedShow> PlanAsync(ExportedShow show, CancellationToken cancellationToken)
    {
        ParsedFeed? feed = null;
        string? error = null;
        var feedUrl = show.FeedUrls[0];
        foreach (var url in show.FeedUrls)
        {
            try
            {
                feed = await library.DownloadAsync(url, cancellationToken).ConfigureAwait(false);
                feedUrl = url;
                error = null;
                break;
            }
            catch (FeedUnavailableException e)
            {
                error ??= e.Message;
            }
        }

        // Keep the address of a show that is already in the library, so it isn't added twice.
        feedUrl = show.FeedUrls.FirstOrDefault(u => store.FindShow(u) != null) ?? feedUrl;
        return Match(show, feedUrl, feed, error);
    }

    private static PlannedShow Match(ExportedShow show, string feedUrl, ParsedFeed? feed, string? error)
    {
        var feedEpisodes = feed?.Episodes ?? [];
        var feedGuids = feedEpisodes.Select(e => e.Guid).ToHashSet();
        var exportedGuids = show.Episodes.Select(e => e.Guid).ToHashSet();
        var unclaimedByTitle = feedEpisodes
            .Where(e => !exportedGuids.Contains(e.Guid))
            .ToLookup(e => e.Title, StringComparer.OrdinalIgnoreCase);

        var statuses = new List<EpisodeStatus>();
        var unmatched = new List<ExportedEpisode>();
        var matchedCount = 0;
        var skippedCount = 0;
        foreach (var episode in show.Episodes)
        {
            var guid = feedGuids.Contains(episode.Guid) ? episode.Guid : FindByTitle(episode, unclaimedByTitle);
            if (guid != null)
            {
                matchedCount++;
            }
            else if (episode.Status == PlayStatus.Unplayed)
            {
                skippedCount++;
            }
            else
            {
                unmatched.Add(episode);
            }

            if (episode.Status != PlayStatus.Unplayed)
            {
                statuses.Add(new EpisodeStatus(guid ?? episode.Guid, episode.Status));
            }
        }

        return new PlannedShow(feed?.Title ?? show.Title, feedUrl, feed, error, statuses, matchedCount, unmatched, skippedCount);
    }

    private static string? FindByTitle(ExportedEpisode episode, ILookup<string, ParsedEpisode> byTitle)
    {
        if (episode.Title == null || episode.PublishedAt == null)
        {
            return null;
        }

        var candidates = byTitle[episode.Title]
            .Where(e => e.PublishedAt != null && (e.PublishedAt.Value - episode.PublishedAt.Value).Duration() < TimeSpan.FromDays(1))
            .Take(2)
            .ToList();
        return candidates.Count == 1 ? candidates[0].Guid : null;
    }
}
