using System.Globalization;
using SimplePod.Core.Storage;

namespace SimplePod.Core.Import;

internal static class ApplePrivacyReader
{
    public static AppleExport Read(IReadOnlyList<CsvTable> files)
    {
        var showFiles = files.Where(f => f.Has("Feed URL") && f.Has("Subscribed?")).ToList();
        var stateFiles = files.Where(f => f.Has("Feed URL") && f.Has("Episode ID") && f.Has("Has been played?")).ToList();
        if (showFiles.Count == 0)
        {
            throw new AppleExportException(stateFiles.Count == 0
                ? "This isn't an Apple Podcasts library or privacy export."
                : "\"Your Podcasts.csv\" is needed as well, because it lists the shows you follow.");
        }

        if (stateFiles.Count == 0)
        {
            throw new AppleExportException("\"Podcasts Playstate.csv\" is needed as well, because it lists what you've played.");
        }

        var episodes = stateFiles
            .SelectMany(f => f.Rows.Select(r => (Url: f.Get(r, "Feed URL"), Episode: ReadEpisode(f, r))))
            .Where(e => e.Url != null && e.Episode != null)
            .ToLookup(e => e.Url!, e => e.Episode!);

        var shows = new Dictionary<string, ExportedShow>();
        var skipped = new List<string>();
        foreach (var file in showFiles)
        {
            foreach (var row in file.Rows.Where(r => IsYes(file.Get(r, "Subscribed?"))))
            {
                var url = file.Get(row, "Feed URL");
                var title = file.Get(row, "Title") ?? url ?? "Untitled podcast";
                if (url == null)
                {
                    skipped.Add(title);
                }
                else
                {
                    shows.TryAdd(url, new ExportedShow(title, [url], episodes[url].ToList()));
                }
            }
        }

        return new AppleExport(shows.Values.ToList(), skipped);
    }

    private static ExportedEpisode? ReadEpisode(CsvTable file, IReadOnlyList<string> row)
    {
        var guid = file.Get(row, "Episode ID");
        if (guid == null)
        {
            return null;
        }

        var hasPosition = double.TryParse(file.Get(row, "Playback position"), NumberStyles.Float,
            CultureInfo.InvariantCulture, out var seconds) && seconds is > 0 and < 1e8;
        var status = IsYes(file.Get(row, "Has been played?")) ? PlayStatus.Played
            : hasPosition ? PlayStatus.PartiallyPlayed(TimeSpan.FromSeconds(seconds))
            : PlayStatus.Unplayed;
        return new ExportedEpisode(guid, null, null, status);
    }

    private static bool IsYes(string? value) => value?.ToLowerInvariant() is "yes" or "true" or "1";
}
