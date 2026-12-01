using System.Text.Json.Nodes;
using PyroLauncher.Core;

namespace PyroLauncher.Content;

/// <summary>
/// Looks up the Modrinth / CurseForge categories of installed items, so the category filter works on them the same way it
/// works on search results. Results are kept for the session.
/// </summary>
public static class ContentCategories
{
    private static readonly Dictionary<string, HashSet<string>> Cache = [];
    private static readonly SemaphoreSlim Lock = new(1, 1);

    /// <summary>Letters and digits in lower case, so a Modrinth slug ("game-mechanics") matches a CurseForge name ("Game Mechanics").</summary>
    public static string Norm(string s) => new string(s.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

    public static async Task ResolveAsync(IReadOnlyList<LocalItem> items, CancellationToken ct = default)
    {
        await Lock.WaitAsync(ct);
        try
        {
            var mr = new List<string>();
            var cf = new List<long>();
            foreach (var i in items)
            {
                if (i.Categories != null || i.Ref is not { } r || Cache.ContainsKey(Key(r))) continue;
                if (r.Source == ContentSource.Modrinth) mr.Add(r.ProjectId);
                else if (long.TryParse(r.ProjectId, out var id)) cf.Add(id);
            }

            try
            {
                foreach (var chunk in mr.Distinct().Chunk(200))
                {
                    var ids = new JsonArray(chunk.Select(i => (JsonNode)i).ToArray()).ToJsonString();
                    var arr = await Http.GetJsonAsync($"https://api.modrinth.com/v2/projects?ids={Uri.EscapeDataString(ids)}", ct) as JsonArray;
                    foreach (var p in arr ?? [])
                        if (p.Str("id") is { } id)
                            Cache[$"mr:{id}"] = p.Strings("categories").Concat(p.Strings("additional_categories")).Select(Norm).ToHashSet();
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { Log.Warn($"Modrinth category lookup failed: {ex.Message}"); }

            if (cf.Count > 0 && CurseForgeApi.HasKey)
            {
                try
                {
                    foreach (var chunk in cf.Distinct().Chunk(200))
                    {
                        var body = new JsonObject { ["modIds"] = new JsonArray(chunk.Select(i => (JsonNode)i).ToArray()) };
                        var data = (await Http.PostJsonAsync("https://api.curseforge.com/v1/mods", body, ct, CurseForgeApi.Auth)).Arr("data");
                        foreach (var m in data)
                            Cache[$"cf:{m.Long("id")}"] = m.Arr("categories").Select(c => Norm(c.Str("name") ?? "")).Where(c => c.Length > 0).ToHashSet();
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { Log.Warn($"CurseForge category lookup failed: {ex.Message}"); }
            }

            foreach (var i in items)
                if (i.Categories == null && i.Ref is { } r && Cache.TryGetValue(Key(r), out var cats)) i.Categories = cats;
        }
        finally { Lock.Release(); }
    }

    private static string Key(ContentRef r) => (r.Source == ContentSource.Modrinth ? "mr:" : "cf:") + r.ProjectId;
}
