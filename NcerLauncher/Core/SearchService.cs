using TinyPinyin;

namespace NcerLauncher.Core;

public sealed record AppSearchResult(AppEntry App, string FolderPath, int Rank = 0);

internal sealed class SearchName
{
    private readonly string text;
    private readonly string pinyin;
    private readonly string initials;

    public SearchName(string name)
    {
        text = name.ToLowerInvariant();
        var syllables = text.Where(c => !char.IsWhiteSpace(c))
            .Select(c => PinyinHelper.GetPinyin(c).ToLowerInvariant()).Where(s => s.Length > 0).ToArray();
        pinyin = string.Concat(syllables);
        initials = string.Concat(syllables.Select(s => s[0]));
    }

    public int Rank(string query)
    {
        if (text == query) return 0;
        if (text.StartsWith(query, StringComparison.Ordinal)) return 1;
        if (text.Contains(query)) return 2;
        return pinyin.Contains(query) || initials.Contains(query) ? 3 : 99;
    }
}

public sealed class SearchService
{
    private Func<string, bool> pinned = _ => false;
    private Func<string, double> score = _ => 0;
    private Func<string, DateTimeOffset> recent = _ => DateTimeOffset.MinValue;
    public void SetRanking(Func<string, bool> isPinned, Func<string, double> usageScore, Func<string, DateTimeOffset> lastUsed)
    { pinned = isPinned; score = usageScore; recent = lastUsed; }
    private List<(AppEntry App, string Name, SearchName Match, SearchName[] Keywords)> index = [];
    private Dictionary<string, string> paths = [];
    public void Rebuild(IEnumerable<AppEntry> apps, LauncherState state)
    {
        var layout = new LayoutService(state);
        paths = apps.ToDictionary(a => a.Id, a => layout.DisplayPath(a.Id));
        index = apps.Select(a =>
        {
            var name = state.Aliases.GetValueOrDefault(a.Id, a.Name);
            return (a, name.ToLowerInvariant(), new SearchName(name),
                a.SearchKeywords.Select(keyword => new SearchName(keyword)).ToArray());
        }).ToList();
    }
    public IReadOnlyList<AppSearchResult> SearchWithPaths(string query)
    {
        query = query.Trim().ToLowerInvariant();
        if (query.Length == 0) return [];
        return index.Select(e =>
        {
            int rank = e.Match.Rank(query);
            if (rank == 99 && e.Keywords.Any(keyword => keyword.Rank(query) < 99)) rank = 4;
            return (e.App, e.Name, Rank: rank);
        })
            .Where(e => e.Rank < 99).OrderBy(e => e.Rank).ThenByDescending(e => pinned(e.App.Id)).ThenByDescending(e => score(e.App.Id)).ThenByDescending(e => recent(e.App.Id)).ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).Select(e => new AppSearchResult(e.App, paths.GetValueOrDefault(e.App.Id, ""), e.Rank)).ToList();
    }
    public IReadOnlyList<AppEntry> Search(string query) => SearchWithPaths(query).Select(r => r.App).ToList();
}
