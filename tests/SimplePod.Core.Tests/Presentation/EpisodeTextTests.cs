using System.Globalization;
using SimplePod.Core.Presentation;
using SimplePod.Core.Storage;

namespace SimplePod.Core.Tests.Presentation;

public class EpisodeTextTests
{
    public EpisodeTextTests() => CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

    private static string Details(PlayStatus status, double? minutes = 62, bool dated = true) => EpisodeText.Details(new Episode(
        1, 1, "g", "T", null,
        dated ? new DateTimeOffset(new DateTime(2024, 3, 5, 12, 0, 0, DateTimeKind.Local)) : null,
        minutes is { } m ? TimeSpan.FromMinutes(m) : null, "https://example.com/a.mp3", true, status));

    [Fact]
    public void ShowsDateLengthAndStatus()
    {
        Assert.Equal("Mar 5, 2024 · 1 hr 2 min", Details(PlayStatus.Unplayed));
        Assert.Equal("Mar 5, 2024 · 1 hr 2 min · Played", Details(PlayStatus.Played));
    }

    [Theory]
    [InlineData(0.2, "1 min")]
    [InlineData(45, "45 min")]
    [InlineData(59.7, "1 hr")]
    [InlineData(120, "2 hr")]
    public void FormatsLength(double minutes, string expected)
    {
        Assert.Equal(expected, Details(PlayStatus.Unplayed, minutes, dated: false));
    }

    [Fact]
    public void ShowsTimeLeft()
    {
        var status = PlayStatus.PartiallyPlayed(TimeSpan.FromMinutes(32));

        Assert.Equal("30 min left", Details(status, dated: false));
        Assert.Equal("In progress", Details(status, minutes: null, dated: false));
        Assert.Equal("In progress", Details(status, minutes: 10, dated: false));
    }

    [Fact]
    public void LeavesOutWhatIsUnknown()
    {
        Assert.Equal("", Details(PlayStatus.Unplayed, minutes: null, dated: false));
        Assert.Equal("", Details(PlayStatus.Unplayed, minutes: 0, dated: false));
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData("  ", "")]
    [InlineData("Plain\r\ntext", "Plain\ntext")]
    [InlineData("<p>One\n two</p><p>Tom &amp; <b>Jerry</b></p>", "One two\n\nTom & Jerry")]
    [InlineData("A<br/>B<br>C", "A\nB\nC")]
    [InlineData("<ul><li>One</li><li>Two</li></ul>", "• One\n\n• Two")]
    [InlineData("<a href=\"https://example.com\">Link</a>&nbsp;here", "Link here")]
    [InlineData("1 < 2 and 3 > 2", "1 < 2 and 3 > 2")]
    [InlineData("&lt;tag&gt;", "<tag>")]
    public void ConvertsHtmlToPlainText(string? html, string expected)
    {
        Assert.Equal(expected, EpisodeText.PlainText(html));
    }
}
