using System.Net;
using System.Text.RegularExpressions;

namespace PyroLauncher.Core;

/// <param name="Updates">The individual versions of a release group (newest first); empty for a single-version release.</param>
public record ChangelogRelease(string Version, string Title, string Date, IReadOnlyList<string> Items, IReadOnlyList<ChangelogRelease> Updates)
{
    /// <summary>Null for entries without a plain version number, like "Pre-1.7".</summary>
    public Version? ParsedVersion => System.Version.TryParse(Version, out var v) ? Changelog.Normalize(v) : null;
}

/// <summary>Release notes scraped from the roadmap page on the website.</summary>
public static partial class Changelog
{
    public static string PageUrl(string lang) => lang == "ru" ? "https://launcher.pyrobyte.top/ru/roadmap" : "https://launcher.pyrobyte.top/roadmap";

    public static async Task<List<ChangelogRelease>> FetchAsync(string lang, CancellationToken ct = default)
        => Parse(await Http.GetStringAsync(PageUrl(lang), ct));

    public static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    /// <summary>Every single version in (<paramref name="from"/>, <paramref name="to"/>], newest first.</summary>
    public static List<ChangelogRelease> Between(IEnumerable<ChangelogRelease> releases, Version from, Version to)
    {
        from = Normalize(from);
        to = Normalize(to);
        return releases
            .SelectMany(r => r.Updates.Count > 0 ? r.Updates : [r])
            .Where(r => r.ParsedVersion is { } v && v > from && v <= to)
            .OrderByDescending(r => r.ParsedVersion)
            .ToList();
    }

    public static List<ChangelogRelease> Parse(string html)
    {
        var list = new List<ChangelogRelease>();
        foreach (Match a in ArticleRx().Matches(html))
        {
            var body = a.Groups[1].Value;
            var cut = body.IndexOf("<details", StringComparison.Ordinal);
            var details = cut >= 0 ? body[cut..] : "";
            if (cut >= 0) body = body[..cut];

            var version = Text(VersionRx().Match(body));
            var latest = Text(LatestRx().Match(body));
            if (latest.Length > 0) version += " " + latest;

            var updates = UpdateRx().Matches(details).Select(u => Entry(u.Groups[1].Value, Text(UpdateVersionRx().Match(u.Groups[1].Value)),
                Text(UpdateTitleRx().Match(u.Groups[1].Value)))).ToList();
            list.Add(Entry(body, version, Text(TitleRx().Match(body))) with { Updates = updates });
        }
        return list;
    }

    private static ChangelogRelease Entry(string html, string version, string title) =>
        new(version, title, Text(DateRx().Match(html)),
            ItemRx().Matches(ListRx().Match(html).Groups[1].Value).Select(Text).Where(s => s.Length > 0).ToList(), []);

    private static string Text(Match m) =>
        m.Success ? WebUtility.HtmlDecode(TagRx().Replace(m.Groups[1].Value, "")).Trim() : "";

    [GeneratedRegex("""<article class="rm-item[^"]*">(.*?)</article>""", RegexOptions.Singleline)] private static partial Regex ArticleRx();
    [GeneratedRegex("""class="rm-version">(.*?)</span>""", RegexOptions.Singleline)] private static partial Regex VersionRx();
    [GeneratedRegex("""class="rm-latest">(.*?)</span>""", RegexOptions.Singleline)] private static partial Regex LatestRx();
    [GeneratedRegex("""<h3[^>]*>(.*?)</h3>""", RegexOptions.Singleline)] private static partial Regex TitleRx();
    [GeneratedRegex("""<div class="rm-update">(.*?</ul>)""", RegexOptions.Singleline)] private static partial Regex UpdateRx();
    [GeneratedRegex("""class="rm-version sm">(.*?)</span>""", RegexOptions.Singleline)] private static partial Regex UpdateVersionRx();
    [GeneratedRegex("""<strong[^>]*>(.*?)</strong>""", RegexOptions.Singleline)] private static partial Regex UpdateTitleRx();
    [GeneratedRegex("""class="rm-date[^"]*">(.*?)</span>""", RegexOptions.Singleline)] private static partial Regex DateRx();
    [GeneratedRegex("""<ul[^>]*>(.*?)</ul>""", RegexOptions.Singleline)] private static partial Regex ListRx();
    [GeneratedRegex("""<li[^>]*>(.*?)</li>""", RegexOptions.Singleline)] private static partial Regex ItemRx();
    [GeneratedRegex("<[^>]+>")] private static partial Regex TagRx();
}
