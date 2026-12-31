using Microsoft.Data.Sqlite;
using SimplePod.Core.Storage;

namespace SimplePod.Core.Import;

internal static class AppleDatabaseReader
{
    private static readonly DateTimeOffset AppleEpoch = new(2001, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public static AppleExport Read(string path)
    {
        try
        {
            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = path,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false
            }.ToString());
            connection.Open();

            RequireColumns(connection, "ZMTPODCAST", "ZUUID", "ZTITLE", "ZFEEDURL", "ZSUBSCRIBED");
            RequireColumns(connection, "ZMTEPISODE", "ZPODCASTUUID", "ZGUID", "ZTITLE", "ZPUBDATE", "ZPLAYSTATE", "ZPLAYHEAD");
            return ReadShows(connection, ReadEpisodes(connection));
        }
        catch (SqliteException e)
        {
            throw new AppleExportException("The Apple Podcasts library is damaged or incomplete.", e);
        }
    }

    private static AppleExport ReadShows(SqliteConnection connection, ILookup<string, ExportedEpisode> episodes)
    {
        // Older versions of the Podcasts app don't have the updated address.
        var updatedUrl = Columns(connection, "ZMTPODCAST").Contains("ZUPDATEDFEEDURL") ? "ZUPDATEDFEEDURL" : "NULL";
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT ZUUID, ZTITLE, {updatedUrl}, ZFEEDURL FROM ZMTPODCAST WHERE ZSUBSCRIBED = 1 ORDER BY ZTITLE";
        using var reader = command.ExecuteReader();

        var shows = new List<ExportedShow>();
        var skipped = new List<string>();
        while (reader.Read())
        {
            var urls = new[] { Text(reader, 2), Text(reader, 3) }.OfType<string>().Distinct().ToList();
            var title = Text(reader, 1) ?? urls.FirstOrDefault() ?? "Untitled podcast";
            if (urls.Count == 0)
            {
                skipped.Add(title);
            }
            else
            {
                shows.Add(new ExportedShow(title, urls, episodes[Text(reader, 0) ?? ""].ToList()));
            }
        }

        return new AppleExport(shows, skipped);
    }

    private static ILookup<string, ExportedEpisode> ReadEpisodes(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT ZPODCASTUUID, ZGUID, ZTITLE, ZPUBDATE, ZPLAYSTATE, ZPLAYHEAD FROM ZMTEPISODE
            WHERE ZPODCASTUUID IN (SELECT ZUUID FROM ZMTPODCAST WHERE ZSUBSCRIBED = 1)
            """;
        using var reader = command.ExecuteReader();

        var episodes = new List<(string ShowId, ExportedEpisode Episode)>();
        while (reader.Read())
        {
            if (Text(reader, 1) is { } guid)
            {
                episodes.Add((reader.GetString(0), new ExportedEpisode(
                    guid,
                    Text(reader, 2),
                    reader.IsDBNull(3) ? null : AppleEpoch.AddSeconds(reader.GetDouble(3)),
                    Status(reader.IsDBNull(4) ? null : reader.GetInt64(4), reader.IsDBNull(5) ? 0 : reader.GetDouble(5)))));
            }
        }

        return episodes.ToLookup(e => e.ShowId, e => e.Episode);
    }

    private static PlayStatus Status(long? playState, double playhead) => playState switch
    {
        0 => PlayStatus.Played,
        1 when playhead > 0 => PlayStatus.PartiallyPlayed(TimeSpan.FromSeconds(playhead)),
        _ => PlayStatus.Unplayed
    };

    private static void RequireColumns(SqliteConnection connection, string table, params string[] required)
    {
        var columns = Columns(connection, table);
        if (columns.Count == 0)
        {
            throw new AppleExportException($"This isn't an Apple Podcasts library, or its format has changed (no {table} table).");
        }

        var missing = required.Where(c => !columns.Contains(c)).ToList();
        if (missing.Count > 0)
        {
            throw new AppleExportException(
                $"The Apple Podcasts library format has changed ({table} has no {string.Join(", ", missing)}).");
        }
    }

    private static HashSet<string> Columns(SqliteConnection connection, string table)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM pragma_table_info($table)";
        command.Parameters.AddWithValue("$table", table);
        using var reader = command.ExecuteReader();
        var columns = new HashSet<string>();
        while (reader.Read())
        {
            columns.Add(reader.GetString(0));
        }

        return columns;
    }

    private static string? Text(SqliteDataReader reader, int column) =>
        reader.IsDBNull(column) || string.IsNullOrWhiteSpace(reader.GetString(column)) ? null : reader.GetString(column).Trim();
}
