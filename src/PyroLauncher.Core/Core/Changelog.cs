using System.Net;
using System.Text.RegularExpressions;

namespace PyroLauncher.Core;

public record ChangelogRelease(string Version, string Title, string Date, IReadOnlyList<string> Items);

/// <summary>Release notes scraped from the roadmap page on the website.</summary>
public static partial class Changelog
{
    public static string PageUrl(string lang) => lang == "ru" ? "https://launcher.pyrobyte.top/ru/roadmap" : "https://launcher.pyrobyte.top/roadmap";

    public static async Task<List<ChangelogRelease>> FetchAsync(string lang, CancellationToken ct = default)
        => Parse(await Http.GetStringAsync(PageUrl(lang), ct));

    public static List<ChangelogRelease> Parse(string html)
    {
        var list = new List<ChangelogRelease>();
        foreach (Match a in ArticleRx().Matches(html))
        {
            // Hotfix breakdown lives in <details>; the summary above it already merges all of its items.
            var body = a.Groups[1].Value;
            var cut = body.IndexOf("<details", StringComparison.Ordinal);
            if (cut >= 0) body = body[..cut];

            var version = Text(VersionRx().Match(body));
            var latest = Text(LatestRx().Match(body));
            if (latest.Length > 0) version += " " + latest;
            var items = ItemRx().Matches(ListRx().Match(body).Groups[1].Value).Select(Text).Where(s => s.Length > 0).ToList();
            list.Add(new(version, Text(TitleRx().Match(body)), Text(DateRx().Match(body)), items));
        }
        return list;
    }

    private static string Text(Match m) =>
        m.Success ? WebUtility.HtmlDecode(TagRx().Replace(m.Groups[1].Value, "")).Trim() : "";

    [GeneratedRegex("""<article class="rm-item[^"]*">(.*?)</article>""", RegexOptions.Singleline)] private static partial Regex ArticleRx();
    [GeneratedRegex("""class="rm-version">(.*?)</span>""", RegexOptions.Singleline)] private static partial Regex VersionRx();
    [GeneratedRegex("""class="rm-latest">(.*?)</span>""", RegexOptions.Singleline)] private static partial Regex LatestRx();
    [GeneratedRegex("""<h3[^>]*>(.*?)</h3>""", RegexOptions.Singleline)] private static partial Regex TitleRx();
    [GeneratedRegex("""class="rm-date[^"]*">(.*?)</span>""", RegexOptions.Singleline)] private static partial Regex DateRx();
    [GeneratedRegex("""<ul[^>]*>(.*?)</ul>""", RegexOptions.Singleline)] private static partial Regex ListRx();
    [GeneratedRegex("""<li[^>]*>(.*?)</li>""", RegexOptions.Singleline)] private static partial Regex ItemRx();
    [GeneratedRegex("<[^>]+>")] private static partial Regex TagRx();
}
