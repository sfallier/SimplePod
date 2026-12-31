using SimplePod.Core.Feeds;
using SimplePod.Core.Storage;

namespace SimplePod.Core.Library;

public sealed record RefreshFailure(Show Show, string Message);

public sealed class FeedUnavailableException(string message, Exception? innerException = null)
    : Exception(message, innerException);

public sealed class PodcastLibrary(HttpClient http, PodcastStore store)
{
    private const int MaxParallelDownloads = 6;

    // Keeps a refresh from bringing back a show that is being removed.
    private readonly Lock saveLock = new();

    /// <summary>Subscribes to a feed, or refreshes it if it is already in the library.</summary>
    /// <exception cref="FeedUnavailableException">The feed can't be downloaded or read.</exception>
    public async Task<Show> SubscribeAsync(string feedUrl, CancellationToken cancellationToken = default)
    {
        var url = NormalizeUrl(feedUrl);
        var feed = await DownloadAsync(url, cancellationToken).ConfigureAwait(false);
        lock (saveLock)
        {
            return store.SaveFeed(url, feed);
        }
    }

    /// <summary>Refreshes every show and returns the ones that failed.</summary>
    public async Task<IReadOnlyList<RefreshFailure>> RefreshAllAsync(CancellationToken cancellationToken = default)
    {
        var failures = new List<RefreshFailure>();
        var options = new ParallelOptions
        {
            MaxDegreeOfParallelism = MaxParallelDownloads,
            CancellationToken = cancellationToken
        };

        await Parallel.ForEachAsync(store.GetShows(), options, async (show, token) =>
        {
            try
            {
                var feed = await DownloadAsync(show.FeedUrl, token).ConfigureAwait(false);
                lock (saveLock)
                {
                    if (store.FindShow(show.FeedUrl) != null)
                    {
                        store.SaveFeed(show.FeedUrl, feed);
                    }
                }
            }
            catch (FeedUnavailableException e)
            {
                lock (failures)
                {
                    failures.Add(new RefreshFailure(show, e.Message));
                }
            }
        }).ConfigureAwait(false);

        return failures;
    }

    public void Unsubscribe(long showId)
    {
        lock (saveLock)
        {
            store.DeleteShow(showId);
        }
    }

    private static string NormalizeUrl(string feedUrl)
    {
        var url = feedUrl.Trim();
        if (url.StartsWith("feed://", StringComparison.OrdinalIgnoreCase))
        {
            url = "https://" + url["feed://".Length..];
        }
        else if (!url.Contains("://"))
        {
            url = "https://" + url;
        }

        return Uri.TryCreate(url, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
                ? url
                : throw new FeedUnavailableException("That isn't a valid web address.");
    }

    internal async Task<ParsedFeed> DownloadAsync(string url, CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            // Some podcast hosts reject requests without a user agent.
            request.Headers.UserAgent.ParseAdd("SimplePod/1.0");
            using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw new FeedUnavailableException($"The podcast's server returned an error ({(int)response.StatusCode}).");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            return FeedParser.Parse(stream);
        }
        catch (FeedParseException e)
        {
            throw new FeedUnavailableException("That address isn't a podcast feed.", e);
        }
        catch (HttpRequestException e)
        {
            throw new FeedUnavailableException("The podcast's server couldn't be reached.", e);
        }
        catch (OperationCanceledException e) when (!cancellationToken.IsCancellationRequested)
        {
            throw new FeedUnavailableException("The podcast's server took too long to respond.", e);
        }
    }
}
