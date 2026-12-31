using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using SimplePod.Core.Storage;

namespace SimplePod.Core.Presentation;

public static partial class EpisodeText
{
    /// <summary>One line such as "Mar 5, 2024 · 1 hr 2 min · Played".</summary>
    public static string Details(Episode episode)
    {
        var parts = new List<string>();
        if (episode.PublishedAt is { } published)
        {
            parts.Add(published.ToLocalTime().ToString("MMM d, yyyy", CultureInfo.CurrentCulture));
        }

        var remaining = episode.Duration - episode.Status.Position;
        if (episode.Status.State == PlayState.PartiallyPlayed)
        {
            parts.Add(remaining > TimeSpan.Zero ? $"{Length(remaining.Value)} left" : "In progress");
        }
        else if (episode.Duration > TimeSpan.Zero)
        {
            parts.Add(Length(episode.Duration.Value));
        }

        if (episode.Status.State == PlayState.Played)
        {
            parts.Add("Played");
        }

        return string.Join(" · ", parts);
    }

    /// <summary>Turns HTML show notes into readable plain text.</summary>
    public static string PlainText(string? html)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return "";
        }

        var text = html;
        if (BlockTag().IsMatch(text))
        {
            // Line breaks in HTML source don't mean anything.
            text = SourceWhitespace().Replace(text, " ");
            text = ListItem().Replace(text, "\n• ");
            text = LineBreak().Replace(text, "\n");
            text = BlockTag().Replace(text, "\n\n");
        }

        text = WebUtility.HtmlDecode(Tag().Replace(text, "")).Replace('\u00a0', ' ').Replace("\r\n", "\n");
        text = SpaceAroundLineBreak().Replace(text, "\n");
        return ExtraLineBreaks().Replace(text, "\n\n").Trim();
    }

    private static string Length(TimeSpan length)
    {
        var minutes = Math.Max(1, (int)Math.Round(length.TotalMinutes));
        return minutes < 60 ? $"{minutes} min"
            : minutes % 60 == 0 ? $"{minutes / 60} hr"
            : $"{minutes / 60} hr {minutes % 60} min";
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex SourceWhitespace();

    [GeneratedRegex(@"<li\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex ListItem();

    [GeneratedRegex(@"<br\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex LineBreak();

    [GeneratedRegex(@"</?(p|div|ul|ol|li|br|h[1-6]|blockquote)\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex BlockTag();

    [GeneratedRegex(@"</?[a-z][^>]*>|<!--.*?-->", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Tag();

    [GeneratedRegex(@"[ \t]*\n[ \t]*")]
    private static partial Regex SpaceAroundLineBreak();

    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex ExtraLineBreaks();
}
