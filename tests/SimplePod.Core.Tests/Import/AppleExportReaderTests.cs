using System.IO.Compression;
using SimplePod.Core.Import;
using SimplePod.Core.Storage;

namespace SimplePod.Core.Tests.Import;

public sealed class AppleExportReaderTests : IDisposable
{
    private const string Schema =
        """
        PRAGMA journal_mode = WAL;
        CREATE TABLE ZMTPODCAST (ZUUID TEXT, ZTITLE TEXT, ZFEEDURL TEXT, ZUPDATEDFEEDURL TEXT, ZSUBSCRIBED INTEGER);
        CREATE TABLE ZMTEPISODE (ZPODCASTUUID TEXT, ZGUID TEXT, ZTITLE TEXT, ZPUBDATE INTEGER, ZPLAYSTATE INTEGER,
            ZPLAYHEAD REAL, ZPLAYCOUNT INTEGER);
        """;

    private const string ShowsCsv =
        "Added on,Feed URL,Title,Subscribed?,Last touched on\r\n" +
        "2024-01-01T00:00:00Z,https://example.com/a,\"One, \"\"Two\"\"\",Yes,\r\n" +
        "2024-01-01T00:00:00Z,https://example.com/b,Not followed,No,\r\n" +
        "2024-01-01T00:00:00Z,,No address,Yes,\r\n";

    private const string StateCsv =
        "Feed URL,Episode ID,Last played on,Playback position,Play count,Has been played?\n" +
        "https://example.com/a,g1,,0,0,Yes\n" +
        "https://example.com/a,g2,,61.5,0,No\n" +
        "https://example.com/a,g3,,0,0,No\n" +
        "https://example.com/a,,,0,0,Yes\n" +
        "https://example.com/b,g4,,0,0,Yes\n";

    private readonly TempDatabase database = new();

    public void Dispose() => database.Dispose();

    private string WriteFile(string name, string content)
    {
        var path = Path.Combine(Path.GetDirectoryName(database.FilePath)!, name);
        File.WriteAllText(path, content);
        return path;
    }

    [Fact]
    public void ReadsFollowedShowsAndStatusFromDatabase()
    {
        database.Execute(Schema +
            """
            INSERT INTO ZMTPODCAST VALUES
                ('s1', 'Moved', 'http://example.com/old', 'https://example.com/new', 1),
                ('s2', 'Same', 'https://example.com/same', 'https://example.com/same', 1),
                ('s3', 'Not followed', 'https://example.com/x', NULL, 0),
                ('s4', 'No address', NULL, NULL, 1);
            INSERT INTO ZMTEPISODE VALUES
                ('s1', 'played-count', 'A', 0, 0, 0, 3),
                ('s1', 'played-no-count', 'B', 86400, 0, 0, 0),
                ('s1', 'partial', 'C', NULL, 1, 90.5, 0),
                ('s1', 'partial-no-position', 'D', 0, 1, 0, 0),
                ('s1', 'unplayed-with-count', 'E', 0, 2, 0, 1),
                ('s1', 'unknown-state', NULL, 0, 7, 0, 0),
                ('s1', NULL, 'No guid', 0, 0, 0, 0),
                ('s3', 'other', 'F', 0, 0, 0, 1);
            """);

        var export = AppleExportReader.Read(database.FilePath);

        Assert.Equal(["Moved", "Same"], export.Shows.Select(s => s.Title));
        Assert.Equal(["No address"], export.SkippedShows);
        Assert.Equal(["https://example.com/new", "http://example.com/old"], export.Shows[0].FeedUrls);
        Assert.Equal(["https://example.com/same"], export.Shows[1].FeedUrls);
        Assert.Equal(
        [
            new("played-count", "A", new DateTimeOffset(2001, 1, 1, 0, 0, 0, TimeSpan.Zero), PlayStatus.Played),
            new("played-no-count", "B", new DateTimeOffset(2001, 1, 2, 0, 0, 0, TimeSpan.Zero), PlayStatus.Played),
            new("partial", "C", null, PlayStatus.PartiallyPlayed(TimeSpan.FromSeconds(90.5))),
            new("partial-no-position", "D", new DateTimeOffset(2001, 1, 1, 0, 0, 0, TimeSpan.Zero), PlayStatus.Unplayed),
            new("unplayed-with-count", "E", new DateTimeOffset(2001, 1, 1, 0, 0, 0, TimeSpan.Zero), PlayStatus.Unplayed),
            new("unknown-state", null, new DateTimeOffset(2001, 1, 1, 0, 0, 0, TimeSpan.Zero), PlayStatus.Unplayed)
        ], export.Shows[0].Episodes);
    }

    [Fact]
    public void WorksWithoutTheUpdatedAddressColumn()
    {
        database.Execute(Schema + "ALTER TABLE ZMTPODCAST DROP COLUMN ZUPDATEDFEEDURL;" +
            "INSERT INTO ZMTPODCAST VALUES ('s1', 'Show', 'https://example.com/a', 1);");

        Assert.Equal(["https://example.com/a"], Assert.Single(AppleExportReader.Read(database.FilePath).Shows).FeedUrls);
    }

    [Fact]
    public void NamesAMissingTable()
    {
        database.Execute("CREATE TABLE other (id INTEGER)");

        var error = Assert.Throws<AppleExportException>(() => AppleExportReader.Read(database.FilePath));

        Assert.Contains("ZMTPODCAST", error.Message);
    }

    [Fact]
    public void NamesAMissingColumn()
    {
        database.Execute(Schema + "ALTER TABLE ZMTEPISODE DROP COLUMN ZPLAYSTATE;");

        var error = Assert.Throws<AppleExportException>(() => AppleExportReader.Read(database.FilePath));

        Assert.Contains("ZPLAYSTATE", error.Message);
    }

    [Fact]
    public void RejectsADamagedDatabase()
    {
        var path = WriteFile("bad.sqlite", "SQLite format 3\0" + new string('x', 5000));

        Assert.Throws<AppleExportException>(() => AppleExportReader.Read(path));
    }

    [Fact]
    public void ReadsPrivacyCsvFiles()
    {
        AssertPrivacyExport(AppleExportReader.Read(WriteFile("state.csv", StateCsv), WriteFile("shows.csv", ShowsCsv)));
    }

    [Fact]
    public void ReadsPrivacyFilesFromNestedZip()
    {
        var path = Path.Combine(Path.GetDirectoryName(database.FilePath)!, "export.zip");
        using (var outer = ZipFile.Open(path, ZipArchiveMode.Create))
        using (var innerStream = outer.CreateEntry("Apple Media Services information/Apple_Media_Services.zip").Open())
        using (var inner = new ZipArchive(innerStream, ZipArchiveMode.Create))
        {
            Add(inner, "Stores Activity/Podcasts Playstate.csv", StateCsv);
            Add(inner, "Stores Activity/Your Podcasts.csv", ShowsCsv);
            Add(inner, "Stores Activity/Purchases.csv", "Unrelated\n1");
        }

        AssertPrivacyExport(AppleExportReader.Read(path));

        static void Add(ZipArchive zip, string name, string content)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open());
            writer.Write(content);
        }
    }

    [Theory]
    [InlineData(ShowsCsv, "Playstate")]
    [InlineData(StateCsv, "Your Podcasts")]
    [InlineData("hello", "isn't")]
    [InlineData("", "isn't")]
    public void ExplainsWhichFileIsMissing(string content, string expected)
    {
        var path = WriteFile("one.csv", content);

        Assert.Contains(expected, Assert.Throws<AppleExportException>(() => AppleExportReader.Read(path)).Message);
    }

    private static void AssertPrivacyExport(AppleExport export)
    {
        var show = Assert.Single(export.Shows);
        Assert.Equal("One, \"Two\"", show.Title);
        Assert.Equal(["https://example.com/a"], show.FeedUrls);
        Assert.Equal(
        [
            new("g1", null, null, PlayStatus.Played),
            new("g2", null, null, PlayStatus.PartiallyPlayed(TimeSpan.FromSeconds(61.5))),
            new("g3", null, null, PlayStatus.Unplayed)
        ], show.Episodes);
        Assert.Equal(["No address"], export.SkippedShows);
    }
}
