using TinyPinyin;

namespace NcerLauncher.Core;

public sealed record AppSearchResult(AppEntry App, string FolderPath, int Rank = 0);

public sealed class SearchService
{
    private Func<string, bool> pinned = _ => false;
    private Func<string, double> score = _ => 0;
    private Func<string, DateTimeOffset> recent = _ => DateTimeOffset.MinValue;
    public void SetRanking(Func<string, bool> isPinned, Func<string, double> usageScore, Func<string, DateTimeOffset> lastUsed)
    { pinned = isPinned; score = usageScore; recent = lastUsed; }
    private List<(AppEntry App, string Name, string Pinyin, string Initials)> index = [];
    private Dictionary<string, string> paths = [];
    public void Rebuild(IEnumerable<AppEntry> apps, LauncherState state)
    {
        var layout = new LayoutService(state);
        paths = apps.ToDictionary(a => a.Id, a => layout.DisplayPath(a.Id));
        index = apps.Select(a =>
        {
            var name = state.Aliases.GetValueOrDefault(a.Id, a.Name);
            var syllables = name.Select(c => PinyinHelper.GetPinyin(c).ToLowerInvariant()).ToArray();
            return (a, name.ToLowerInvariant(), string.Concat(syllables), string.Concat(syllables.Select(s => s.Length > 0 ? s[..1] : "")));
        }).ToList();
    }
    public IReadOnlyList<AppSearchResult> SearchWithPaths(string query)
    {
        query = query.Trim().ToLowerInvariant();
        if (query.Length == 0) return [];
        return index.Select(e => (e.App, e.Name, Rank: e.Name == query ? 0
                : e.Name.StartsWith(query) ? 1
                : e.Name.Contains(query) ? 2
                : e.Pinyin.Contains(query) || e.Initials.Contains(query) ? 3
                : e.App.SearchKeywords.Any(keyword => keyword.Contains(query, StringComparison.OrdinalIgnoreCase)) ? 4 : 99))
            .Where(e => e.Rank < 99).OrderBy(e => e.Rank).ThenByDescending(e => pinned(e.App.Id)).ThenByDescending(e => score(e.App.Id)).ThenByDescending(e => recent(e.App.Id)).ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).Select(e => new AppSearchResult(e.App, paths.GetValueOrDefault(e.App.Id, ""), e.Rank)).ToList();
    }
    public IReadOnlyList<AppEntry> Search(string query) => SearchWithPaths(query).Select(r => r.App).ToList();
}
