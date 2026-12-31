using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace SimplePod.Core.Feeds;

public static partial class FeedParser
{
    private const string ItunesNamespace = "http://www.itunes.com/dtds/podcast-1.0.dtd";
    private const string ContentNamespace = "http://purl.org/rss/1.0/modules/content/";

    private static readonly HashSet<string> AudioExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".m4a", ".m4b", ".aac", ".ogg", ".oga", ".opus", ".wav", ".flac"
    };

    private static readonly Dictionary<string, string> TimeZones = new(StringComparer.OrdinalIgnoreCase)
    {
        ["GMT"] = "+00:00", ["UTC"] = "+00:00", ["UT"] = "+00:00", ["Z"] = "+00:00",
        ["EST"] = "-05:00", ["EDT"] = "-04:00",
        ["CST"] = "-06:00", ["CDT"] = "-05:00",
        ["MST"] = "-07:00", ["MDT"] = "-06:00",
        ["PST"] = "-08:00", ["PDT"] = "-07:00"
    };

    private static readonly string[] DateFormats =
        (from month in new[] { "MMM", "MMMM" }
         from year in new[] { "yyyy", "yy" }
         from time in new[] { "H:m:s", "H:m" }
         from zone in new[] { " zzz", "" }
         select $"d {month} {year} {time}{zone}").ToArray();

    public static ParsedFeed Parse(Stream stream)
    {
        var channel = LoadChannel(stream);

        var episodes = Children(channel, "item")
            .Select(ParseEpisode)
            .OfType<ParsedEpisode>()
            .DistinctBy(e => e.Guid)
            .ToList();

        return new ParsedFeed(
            Text(channel, "title") ?? "Untitled podcast",
            Text(channel, "author", ItunesNamespace),
            Text(channel, "description") ?? Text(channel, "summary", ItunesNamespace),
            Children(channel, "image", ItunesNamespace).Select(e => HttpUrl(Attribute(e, "href"))).FirstOrDefault(u => u != null)
                ?? Children(channel, "image").Select(e => HttpUrl(Text(e, "url"))).FirstOrDefault(u => u != null),
            episodes);
    }

    private static XElement LoadChannel(Stream stream)
    {
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        buffer.Position = 0;

        // Some feeds have blank lines before the XML declaration, which XML doesn't allow.
        int next;
        while ((next = buffer.ReadByte()) is ' ' or '\t' or '\r' or '\n')
        {
        }

        if (next >= 0)
        {
            buffer.Position--;
        }

        try
        {
            using var reader = XmlReader.Create(buffer, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Ignore,
                XmlResolver = null,
                CheckCharacters = false
            });
            var root = XDocument.Load(reader).Root!;
            return (root.Name.LocalName == "rss" ? Children(root, "channel").FirstOrDefault() : null)
                ?? throw new FeedParseException("The document is not an RSS podcast feed.");
        }
        catch (XmlException e)
        {
            throw new FeedParseException("The feed is not valid XML.", e);
        }
    }

    private static ParsedEpisode? ParseEpisode(XElement item)
    {
        var audioUrl = Children(item, "enclosure").Select(AudioUrl).FirstOrDefault(u => u != null);
        if (audioUrl == null)
        {
            return null;
        }

        return new ParsedEpisode(
            Text(item, "guid") ?? audioUrl,
            Text(item, "title") ?? Text(item, "title", ItunesNamespace) ?? "Untitled episode",
            Text(item, "description") ?? Text(item, "encoded", ContentNamespace) ?? Text(item, "summary", ItunesNamespace),
            ParseDate(Text(item, "pubDate")),
            ParseDuration(Text(item, "duration", ItunesNamespace)),
            audioUrl);
    }

    private static string? AudioUrl(XElement enclosure)
    {
        var url = HttpUrl(Attribute(enclosure, "url"));
        if (url == null)
        {
            return null;
        }

        var type = Attribute(enclosure, "type") ?? "";
        var isAudio = type.StartsWith("audio/", StringComparison.OrdinalIgnoreCase)
            || (!type.StartsWith("video/", StringComparison.OrdinalIgnoreCase)
                && AudioExtensions.Contains(Path.GetExtension(new Uri(url).AbsolutePath)));
        return isAudio ? url : null;
    }

    private static DateTimeOffset? ParseDate(string? value)
    {
        if (value == null)
        {
            return null;
        }

        const DateTimeStyles styles = DateTimeStyles.AssumeUniversal | DateTimeStyles.AllowWhiteSpaces;

        if (IsoDate().IsMatch(value))
        {
            return DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, styles, out var iso)
                ? iso.ToUniversalTime()
                : null;
        }

        // Weekday names are often wrong, so ignore them.
        var text = Whitespace().Replace(Weekday().Replace(value, ""), " ").Trim();
        var lastSpace = text.LastIndexOf(' ');
        if (lastSpace >= 0 && TimeZones.TryGetValue(text[(lastSpace + 1)..], out var offset))
        {
            text = text[..(lastSpace + 1)] + offset;
        }

        text = CompactOffset().Replace(text, "$1:$2");

        return DateTimeOffset.TryParseExact(text, DateFormats, CultureInfo.InvariantCulture, styles, out var date)
            ? date.ToUniversalTime()
            : null;
    }

    private static TimeSpan? ParseDuration(string? value)
    {
        var parts = value?.Split(':');
        if (parts is not { Length: >= 1 and <= 3 })
        {
            return null;
        }

        double seconds = 0;
        foreach (var part in parts)
        {
            if (!double.TryParse(part, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number))
            {
                return null;
            }

            seconds = seconds * 60 + number;
        }

        return seconds < TimeSpan.FromDays(365).TotalSeconds ? TimeSpan.FromSeconds(Math.Floor(seconds)) : null;
    }

    private static IEnumerable<XElement> Children(XElement parent, string name, string ns = "") =>
        parent.Elements().Where(e => e.Name.LocalName == name
            && string.Equals(e.Name.NamespaceName, ns, StringComparison.OrdinalIgnoreCase));

    private static string? Text(XElement parent, string name, string ns = "") =>
        Children(parent, name, ns).Select(e => NullIfBlank(e.Value)).FirstOrDefault(v => v != null);

    private static string? Attribute(XElement element, string name) => NullIfBlank(element.Attribute(name)?.Value);

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? HttpUrl(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            ? value
            : null;

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}")]
    private static partial Regex IsoDate();

    [GeneratedRegex(@"^\s*[A-Za-z]+\s*,\s*")]
    private static partial Regex Weekday();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"([+-]\d{2})(\d{2})$")]
    private static partial Regex CompactOffset();
}
