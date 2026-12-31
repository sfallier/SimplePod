using System.Text;
using SimplePod.Core.Feeds;

namespace SimplePod.Core.Tests.Feeds;

public class FeedParserTests
{
    private const string Enclosure = "<enclosure url=\"https://example.com/a.mp3\" type=\"audio/mpeg\" length=\"1\"/>";

    private static ParsedFeed Parse(string xml) =>
        FeedParser.Parse(new MemoryStream(Encoding.UTF8.GetBytes(xml)));

    private static ParsedFeed ParseChannel(string content) => Parse(
        "<?xml version=\"1.0\" encoding=\"UTF-8\"?>" +
        "<rss version=\"2.0\" xmlns:itunes=\"http://www.itunes.com/dtds/podcast-1.0.dtd\" " +
        "xmlns:content=\"http://purl.org/rss/1.0/modules/content/\"><channel>" + content + "</channel></rss>");

    private static ParsedEpisode ParseItem(string content) =>
        Assert.Single(ParseChannel($"<item>{content}</item>").Episodes);

    [Fact]
    public void ReadsShowDetails()
    {
        var feed = ParseChannel(
            "<title> My Show </title><itunes:author>Ann Author</itunes:author>" +
            "<description><![CDATA[About <b>things</b>]]></description>" +
            "<itunes:image href=\"https://example.com/art.jpg\"/>" +
            "<image><url>https://example.com/small.jpg</url><title>Logo</title></image>");

        Assert.Equal("My Show", feed.Title);
        Assert.Equal("Ann Author", feed.Author);
        Assert.Equal("About <b>things</b>", feed.Description);
        Assert.Equal("https://example.com/art.jpg", feed.ArtworkUrl);
        Assert.Empty(feed.Episodes);
    }

    [Fact]
    public void FallsBackToRssImage()
    {
        var feed = ParseChannel("<title>S</title><image><url>https://example.com/small.jpg</url></image>");

        Assert.Equal("https://example.com/small.jpg", feed.ArtworkUrl);
    }

    [Fact]
    public void ReadsEpisodeDetails()
    {
        var episode = ParseItem(
            "<title>Tom &amp; Jerry</title><itunes:title>Other</itunes:title><guid isPermaLink=\"false\"> abc-1 </guid>" +
            "<pubDate>Tue, 05 Mar 2024 10:30:00 GMT</pubDate><itunes:duration>1:02:03</itunes:duration>" +
            "<description>Notes</description>" +
            "<enclosure url=\"https://example.com/a.mp3?x=1&amp;y=2\" type=\"audio/mpeg\"/>");

        Assert.Equal("abc-1", episode.Guid);
        Assert.Equal("Tom & Jerry", episode.Title);
        Assert.Equal(new DateTimeOffset(2024, 3, 5, 10, 30, 0, TimeSpan.Zero), episode.PublishedAt);
        Assert.Equal(new TimeSpan(1, 2, 3), episode.Duration);
        Assert.Equal("Notes", episode.Description);
        Assert.Equal("https://example.com/a.mp3?x=1&y=2", episode.AudioUrl);
    }

    [Fact]
    public void UsesContentWhenDescriptionIsEmpty()
    {
        var episode = ParseItem("<description> </description><content:encoded>Full notes</content:encoded>" + Enclosure);

        Assert.Equal("Full notes", episode.Description);
    }

    [Theory]
    [InlineData("")]
    [InlineData("<guid>  </guid>")]
    public void MissingGuidUsesAudioUrl(string guid)
    {
        Assert.Equal("https://example.com/a.mp3", ParseItem(guid + Enclosure).Guid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("<enclosure type=\"audio/mpeg\"/>")]
    [InlineData("<enclosure url=\"\" type=\"audio/mpeg\"/>")]
    [InlineData("<enclosure url=\"/relative.mp3\" type=\"audio/mpeg\"/>")]
    [InlineData("<enclosure url=\"file:///c:/a.mp3\" type=\"audio/mpeg\"/>")]
    [InlineData("<enclosure url=\"https://example.com/a.mp4\" type=\"video/mp4\"/>")]
    [InlineData("<enclosure url=\"https://example.com/a.pdf\" type=\"application/pdf\"/>")]
    public void SkipsItemsWithoutAudio(string enclosure)
    {
        Assert.Empty(ParseChannel($"<item><title>T</title>{enclosure}</item>").Episodes);
    }

    [Theory]
    [InlineData("")]
    [InlineData("type=\"\"")]
    [InlineData("type=\"application/octet-stream\"")]
    public void RecognisesAudioByExtension(string type)
    {
        Assert.Equal("https://example.com/a.MP3?t=1", ParseItem($"<enclosure url=\"https://example.com/a.MP3?t=1\" {type}/>").AudioUrl);
    }

    [Fact]
    public void PicksAudioFromSeveralEnclosures()
    {
        var episode = ParseItem("<enclosure url=\"https://example.com/a.pdf\" type=\"application/pdf\"/>" + Enclosure);

        Assert.Equal("https://example.com/a.mp3", episode.AudioUrl);
    }

    [Fact]
    public void KeepsFirstOfDuplicateGuids()
    {
        var feed = ParseChannel(
            $"<item><title>First</title><guid>1</guid>{Enclosure}</item>" +
            $"<item><title>Second</title><guid>1</guid>{Enclosure}</item>");

        Assert.Equal("First", Assert.Single(feed.Episodes).Title);
    }

    [Theory]
    [InlineData("Tue, 05 Mar 2024 10:30:00 +0000")]
    [InlineData("Tue, 05 Mar 2024 05:30:00 EST")]
    [InlineData("Tue, 05 Mar 2024 02:30:00 PST")]
    [InlineData("Tue, 5 Mar 2024 12:30:00 +02:00")]
    [InlineData("Mon, 05 Mar 2024 10:30:00 GMT")]
    [InlineData("Tuesday, 05 March 2024 10:30:00 UTC")]
    [InlineData("05 Mar 2024 10:30 Z")]
    [InlineData("5 Mar 24 10:30:00 GMT")]
    [InlineData("Tue,  05 Mar 2024  10:30:00")]
    [InlineData("2024-03-05T10:30:00Z")]
    [InlineData("2024-03-05T11:30:00+01:00")]
    public void ParsesDateVariations(string value)
    {
        Assert.Equal(new DateTimeOffset(2024, 3, 5, 10, 30, 0, TimeSpan.Zero),
            ParseItem($"<pubDate>{value}</pubDate>{Enclosure}").PublishedAt);
    }

    [Theory]
    [InlineData("90", 90)]
    [InlineData("90.7", 90)]
    [InlineData("1:30", 90)]
    [InlineData("90:00", 5400)]
    [InlineData("01:00:05", 3605)]
    [InlineData(" 00:45 ", 45)]
    public void ParsesDurationVariations(string value, int seconds)
    {
        Assert.Equal(TimeSpan.FromSeconds(seconds),
            ParseItem($"<itunes:duration>{value}</itunes:duration>{Enclosure}").Duration);
    }

    [Theory]
    [InlineData("soon")]
    [InlineData("")]
    [InlineData("-5")]
    [InlineData("1:2:3:4")]
    [InlineData("99999999999999999999")]
    public void BadValuesDoNotFailTheFeed(string value)
    {
        var episode = ParseItem(
            $"<title>T</title><pubDate>{value}</pubDate><itunes:duration>{value}</itunes:duration>{Enclosure}");

        Assert.Equal("T", episode.Title);
        Assert.Null(episode.PublishedAt);
        Assert.Null(episode.Duration);
    }

    [Fact]
    public void AcceptsNamespaceCaseAndLeadingWhitespace()
    {
        var feed = Parse(
            "\r\n <?xml version=\"1.0\"?><rss xmlns:itunes=\"http://www.itunes.com/DTDs/Podcast-1.0.dtd\">" +
            "<channel><title>S</title><itunes:author>A</itunes:author></channel></rss>");

        Assert.Equal("A", feed.Author);
    }

    [Fact]
    public void HonoursDeclaredEncoding()
    {
        var xml = "<?xml version=\"1.0\" encoding=\"ISO-8859-1\"?><rss><channel><title>Café</title></channel></rss>";

        Assert.Equal("Café", FeedParser.Parse(new MemoryStream(Encoding.Latin1.GetBytes(xml))).Title);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not xml")]
    [InlineData("<html><body/></html>")]
    [InlineData("<rss></rss>")]
    [InlineData("<rss><channel>")]
    public void RejectsDocumentsThatAreNotFeeds(string xml)
    {
        Assert.Throws<FeedParseException>(() => Parse(xml));
    }

    [Fact]
    public void DoesNotExpandCustomEntities()
    {
        Assert.Throws<FeedParseException>(() => Parse(
            "<!DOCTYPE rss [<!ENTITY x \"boom\">]><rss><channel><title>&x;</title></channel></rss>"));
    }
}
