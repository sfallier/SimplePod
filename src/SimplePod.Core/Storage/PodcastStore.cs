using Microsoft.Data.Sqlite;
using SimplePod.Core.Feeds;

namespace SimplePod.Core.Storage;

public sealed class PodcastStore
{
    // Append new versions. Never edit one that has shipped.
    private static readonly string[] Migrations =
    [
        """
        CREATE TABLE shows (
            id INTEGER PRIMARY KEY,
            feed_url TEXT NOT NULL UNIQUE,
            title TEXT NOT NULL,
            author TEXT,
            description TEXT,
            artwork_url TEXT
        );
        CREATE TABLE episodes (
            id INTEGER PRIMARY KEY,
            show_id INTEGER NOT NULL REFERENCES shows(id) ON DELETE CASCADE,
            guid TEXT NOT NULL,
            title TEXT,
            description TEXT,
            published_ms INTEGER,
            duration_ms INTEGER,
            audio_url TEXT,
            in_feed INTEGER NOT NULL,
            play_state INTEGER NOT NULL DEFAULT 0,
            position_ms INTEGER NOT NULL DEFAULT 0,
            UNIQUE (show_id, guid)
        );
        CREATE INDEX ix_episodes_show_published ON episodes (show_id, published_ms);
        """,
        """
        CREATE TABLE queue (
            episode_id INTEGER PRIMARY KEY REFERENCES episodes(id) ON DELETE CASCADE,
            position INTEGER NOT NULL
        );
        CREATE TABLE settings (
            name TEXT PRIMARY KEY,
            value TEXT NOT NULL
        );
        """
    ];

    private const string EpisodeQuery =
        """
        SELECT e.id, e.show_id, e.guid, e.title, e.description, e.published_ms, e.duration_ms, e.audio_url, e.in_feed,
            e.play_state, e.position_ms
        FROM episodes e
        """;

    private const string ShowQuery =
        """
        SELECT id, feed_url, title, author, description, artwork_url,
            (SELECT COUNT(*) FROM episodes e WHERE e.show_id = s.id AND e.audio_url IS NOT NULL AND e.play_state = 0)
        FROM shows s
        """;

    private readonly string connectionString;

    public PodcastStore(string path)
    {
        connectionString = new SqliteConnectionStringBuilder { DataSource = path, ForeignKeys = true }.ToString();
        Migrate();
    }

    public static int SchemaVersion => Migrations.Length;

    /// <summary>Adds or updates a show and its episodes. Played status is never changed.</summary>
    public Show SaveFeed(string feedUrl, ParsedFeed feed)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        var showId = SaveFeed(connection, feedUrl, feed);
        var show = ReadShows(connection, " WHERE id = $id", ("$id", showId)).Single();
        transaction.Commit();
        return show;
    }

    /// <summary>
    /// Saves every show or none. Status only moves forward, from unplayed to partially played to played,
    /// so importing again doesn't undo listening done since.
    /// </summary>
    public void SaveImport(IReadOnlyList<ShowImport> shows)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        foreach (var show in shows)
        {
            var existing = ReadShows(connection, " WHERE feed_url = $url", ("$url", show.FeedUrl)).SingleOrDefault();
            var showId = show.Feed == null && existing != null
                ? existing.Id
                : SaveFeed(connection, show.FeedUrl, show.Feed ?? new ParsedFeed(show.Title, null, null, null, []));

            using var command = Command(connection,
                """
                INSERT INTO episodes (show_id, guid, in_feed, play_state, position_ms)
                VALUES ($show, $guid, 0, $state, $position)
                ON CONFLICT (show_id, guid) DO UPDATE SET
                    play_state = excluded.play_state, position_ms = excluded.position_ms
                WHERE excluded.play_state > play_state
                """,
                ("$show", showId), ("$guid", null), ("$state", null), ("$position", null));
            foreach (var (guid, status) in show.Statuses)
            {
                Set(command, "$guid", guid);
                Set(command, "$state", (int)status.State);
                Set(command, "$position", PositionMs(status));
                command.ExecuteNonQuery();
            }
        }

        transaction.Commit();
    }

    private static long SaveFeed(SqliteConnection connection, string feedUrl, ParsedFeed feed)
    {
        using var saveShow = Command(connection,
            """
            INSERT INTO shows (feed_url, title, author, description, artwork_url)
            VALUES ($url, $title, $author, $description, $artwork)
            ON CONFLICT (feed_url) DO UPDATE SET
                title = excluded.title, author = excluded.author,
                description = excluded.description, artwork_url = excluded.artwork_url
            RETURNING id
            """,
            ("$url", feedUrl), ("$title", feed.Title), ("$author", feed.Author),
            ("$description", feed.Description), ("$artwork", feed.ArtworkUrl));
        var showId = (long)saveShow.ExecuteScalar()!;

        using (var clear = Command(connection, "UPDATE episodes SET in_feed = 0 WHERE show_id = $show", ("$show", showId)))
        {
            clear.ExecuteNonQuery();
        }

        using var saveEpisode = Command(connection,
            """
            INSERT INTO episodes (show_id, guid, title, description, published_ms, duration_ms, audio_url, in_feed)
            VALUES ($show, $guid, $title, $description, $published, $duration, $audio, 1)
            ON CONFLICT (show_id, guid) DO UPDATE SET
                title = excluded.title, description = excluded.description, published_ms = excluded.published_ms,
                duration_ms = excluded.duration_ms, audio_url = excluded.audio_url, in_feed = 1
            """,
            ("$show", showId), ("$guid", null), ("$title", null), ("$description", null),
            ("$published", null), ("$duration", null), ("$audio", null));
        foreach (var episode in feed.Episodes)
        {
            Set(saveEpisode, "$guid", episode.Guid);
            Set(saveEpisode, "$title", episode.Title);
            Set(saveEpisode, "$description", episode.Description);
            Set(saveEpisode, "$published", episode.PublishedAt?.ToUnixTimeMilliseconds());
            Set(saveEpisode, "$duration", (long?)episode.Duration?.TotalMilliseconds);
            Set(saveEpisode, "$audio", episode.AudioUrl);
            saveEpisode.ExecuteNonQuery();
        }

        return showId;
    }

    public IReadOnlyList<Show> GetShows()
    {
        using var connection = Open();
        return ReadShows(connection, " ORDER BY title COLLATE NOCASE, id");
    }

    public Show? FindShow(string feedUrl)
    {
        using var connection = Open();
        return ReadShows(connection, " WHERE feed_url = $url", ("$url", feedUrl)).SingleOrDefault();
    }

    public void DeleteShow(long showId)
    {
        using var connection = Open();
        using var command = Command(connection, "DELETE FROM shows WHERE id = $id", ("$id", showId));
        command.ExecuteNonQuery();
    }

    /// <summary>Returns a show's playable episodes, newest first.</summary>
    public IReadOnlyList<Episode> GetEpisodes(long showId)
    {
        using var connection = Open();
        return ReadEpisodes(connection,
            " WHERE e.show_id = $show AND e.audio_url IS NOT NULL ORDER BY e.published_ms DESC NULLS LAST, e.id",
            ("$show", showId));
    }

    public Episode? FindEpisode(long episodeId)
    {
        using var connection = Open();
        return ReadEpisodes(connection, " WHERE e.id = $id AND e.audio_url IS NOT NULL", ("$id", episodeId)).SingleOrDefault();
    }

    /// <summary>Returns the episode of the same show published next after this one.</summary>
    public Episode? FindNextNewer(Episode episode)
    {
        using var connection = Open();
        return ReadEpisodes(connection,
            """
             WHERE e.show_id = $show AND e.audio_url IS NOT NULL AND e.published_ms > $published
            ORDER BY e.published_ms, e.id LIMIT 1
            """,
            ("$show", episode.ShowId), ("$published", episode.PublishedAt?.ToUnixTimeMilliseconds())).SingleOrDefault();
    }

    public IReadOnlyList<Episode> GetQueue()
    {
        using var connection = Open();
        return ReadEpisodes(connection, " JOIN queue q ON q.episode_id = e.id WHERE e.audio_url IS NOT NULL ORDER BY q.position");
    }

    public void SaveQueue(IReadOnlyList<long> episodeIds)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using (var clear = Command(connection, "DELETE FROM queue"))
        {
            clear.ExecuteNonQuery();
        }

        using var insert = Command(connection,
            "INSERT INTO queue (episode_id, position) VALUES ($id, $position)", ("$id", null), ("$position", null));
        for (var i = 0; i < episodeIds.Count; i++)
        {
            Set(insert, "$id", episodeIds[i]);
            Set(insert, "$position", i);
            insert.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    public string? GetSetting(string name)
    {
        using var connection = Open();
        using var command = Command(connection, "SELECT value FROM settings WHERE name = $name", ("$name", name));
        return (string?)command.ExecuteScalar();
    }

    public void SetSetting(string name, string value)
    {
        using var connection = Open();
        using var command = Command(connection,
            "INSERT INTO settings (name, value) VALUES ($name, $value) ON CONFLICT (name) DO UPDATE SET value = excluded.value",
            ("$name", name), ("$value", value));
        command.ExecuteNonQuery();
    }

    private static List<Episode> ReadEpisodes(
        SqliteConnection connection, string suffix, params (string Name, object? Value)[] parameters)
    {
        using var command = Command(connection, EpisodeQuery + suffix, parameters);
        using var reader = command.ExecuteReader();
        var episodes = new List<Episode>();
        while (reader.Read())
        {
            episodes.Add(new Episode(
                reader.GetInt64(0),
                reader.GetInt64(1),
                reader.GetString(2),
                reader.GetString(3),
                Text(reader, 4),
                reader.IsDBNull(5) ? null : DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(5)),
                reader.IsDBNull(6) ? null : TimeSpan.FromMilliseconds(reader.GetInt64(6)),
                reader.GetString(7),
                reader.GetBoolean(8),
                ReadStatus(reader, 9)));
        }

        return episodes;
    }

    /// <summary>Sets played status by GUID. The episode doesn't have to be in the feed.</summary>
    public void SetPlayStatus(long showId, string guid, PlayStatus status)
    {
        using var connection = Open();
        using var command = Command(connection,
            """
            INSERT INTO episodes (show_id, guid, in_feed, play_state, position_ms)
            VALUES ($show, $guid, 0, $state, $position)
            ON CONFLICT (show_id, guid) DO UPDATE SET
                play_state = excluded.play_state, position_ms = excluded.position_ms
            """,
            ("$show", showId), ("$guid", guid), ("$state", (int)status.State),
            ("$position", PositionMs(status)));
        command.ExecuteNonQuery();
    }

    /// <summary>Returns null when nothing is stored for the GUID.</summary>
    public PlayStatus? GetPlayStatus(long showId, string guid)
    {
        using var connection = Open();
        using var command = Command(connection,
            "SELECT play_state, position_ms FROM episodes WHERE show_id = $show AND guid = $guid",
            ("$show", showId), ("$guid", guid));
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadStatus(reader, 0) : null;
    }

    private void Migrate()
    {
        using var connection = Open();
        using (var wal = Command(connection, "PRAGMA journal_mode = WAL"))
        {
            wal.ExecuteNonQuery();
        }

        using var transaction = connection.BeginTransaction();
        using var getVersion = Command(connection, "PRAGMA user_version");
        var version = (long)getVersion.ExecuteScalar()!;
        if (version > Migrations.Length)
        {
            throw new InvalidOperationException(
                $"The library was saved by a newer version of SimplePod (schema {version}, expected at most {Migrations.Length}).");
        }

        foreach (var migration in Migrations.Skip((int)version))
        {
            using var command = Command(connection, migration);
            command.ExecuteNonQuery();
        }

        using var setVersion = Command(connection, $"PRAGMA user_version = {Migrations.Length}");
        setVersion.ExecuteNonQuery();
        transaction.Commit();
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(connectionString);
        connection.Open();
        return connection;
    }

    private static SqliteCommand Command(SqliteConnection connection, string sql, params (string Name, object? Value)[] parameters)
    {
        // CreateCommand attaches the connection's current transaction.
        var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        return command;
    }

    private static void Set(SqliteCommand command, string name, object? value) =>
        command.Parameters[name].Value = value ?? DBNull.Value;

    private static List<Show> ReadShows(SqliteConnection connection, string suffix, params (string Name, object? Value)[] parameters)
    {
        using var command = Command(connection, ShowQuery + suffix, parameters);
        using var reader = command.ExecuteReader();
        var shows = new List<Show>();
        while (reader.Read())
        {
            shows.Add(new Show(
                reader.GetInt64(0), reader.GetString(1), reader.GetString(2),
                Text(reader, 3), Text(reader, 4), Text(reader, 5), reader.GetInt32(6)));
        }

        return shows;
    }

    private static long PositionMs(PlayStatus status) => (long)Math.Ceiling(status.Position.TotalMilliseconds);

    private static PlayStatus ReadStatus(SqliteDataReader reader, int column) => (PlayState)reader.GetInt32(column) switch
    {
        PlayState.Played => PlayStatus.Played,
        PlayState.PartiallyPlayed => PlayStatus.PartiallyPlayed(TimeSpan.FromMilliseconds(reader.GetInt64(column + 1))),
        _ => PlayStatus.Unplayed
    };

    private static string? Text(SqliteDataReader reader, int column) =>
        reader.IsDBNull(column) ? null : reader.GetString(column);
}
