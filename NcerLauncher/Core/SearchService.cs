using TinyPinyin;

namespace NcerLauncher.Core;

public sealed record AppSearchResult(AppEntry App, string FolderPath);

public sealed class SearchService
{
    private List<(AppEntry App, string Name, string Pinyin, string Initials)> index = [];
    private Dictionary<string, string> paths = [];
    public void Rebuild(IEnumerable<AppEntry> apps, LauncherState state)
    {
        var layout = new LayoutService(state);
        paths = apps.ToDictionary(a => a.Id, a => layout.DisplayPath(a.Id));
        index = apps.Where(a => !state.Hidden.Contains(a.Id)).Select(a =>
        {
            var name = state.Aliases.GetValueOrDefault(a.Id, a.Name);
            var syllables = name.Select(c => PinyinHelper.GetPinyin(c).ToLowerInvariant()).ToArray();
            return (a, name.ToLowerInvariant(), string.Concat(syllables), string.Concat(syllables.Select(s => s.Length > 0 ? s[..1] : "")));
        }).ToList();
    }
    public IReadOnlyList<AppSearchResult> SearchWithPaths(string query) => Search(query).Select(a => new AppSearchResult(a, paths.GetValueOrDefault(a.Id, ""))).ToList();
    public IReadOnlyList<AppEntry> Search(string query)
    {
        query = query.Trim().ToLowerInvariant();
        if (query.Length == 0) return [];
        return index.Select(e => (e.App, e.Name, Rank: e.Name == query ? 0 : e.Name.StartsWith(query) ? 1 : e.Name.Contains(query) ? 2 : e.Pinyin.Contains(query) || e.Initials.Contains(query) ? 3 : 99))
            .Where(e => e.Rank < 99).OrderBy(e => e.Rank).ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).Select(e => e.App).ToList();
    }
}
