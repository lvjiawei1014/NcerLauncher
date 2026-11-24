namespace NcerLauncher.Core;

public sealed class GuidanceState
{
    public bool Enabled { get; set; } = true;
    public HashSet<string> Shown { get; set; } = [];
    public HashSet<string> Used { get; set; } = [];
    public int Opens { get; set; }
    public int Launches { get; set; }
    public DateTimeOffset? LastShown { get; set; }
}

public sealed record GuideTopic(string Id, string TitleKey, string DescriptionKey, string? Page);

public sealed class GuidanceService(GuidanceState state, TimeProvider? clock = null)
{
    private readonly TimeProvider clock = clock ?? TimeProvider.System;
    private bool shownThisOpen;
    public static IReadOnlyList<GuideTopic> Topics { get; } = [
        new("hidden", "GuideHiddenTitle", "GuideHiddenBody", "ManageApps"),
        new("startup", "GuideStartupTitle", "GuideStartupBody", "General"),
        new("search", "GuideSearchTitle", "GuideSearchBody", null),
        new("organize", "GuideOrganizeTitle", "GuideOrganizeBody", null),
        new("quick", "GuideQuickTitle", "GuideQuickBody", null)
    ];
    public void BeginOpen() { state.Opens++; shownThisOpen = false; }
    public bool MarkUsed(string id) => state.Used.Add(id);
    public void RecordLaunch() => state.Launches++;
    public GuideTopic? Candidate(bool startupEnabled, bool busy)
    {
        if (!state.Enabled || shownThisOpen || busy || (state.LastShown is { } last && clock.GetUtcNow() - last < TimeSpan.FromHours(24))) return null;
        return Topics.FirstOrDefault(topic => !state.Shown.Contains(topic.Id) && topic.Id switch
        {
            "hidden" => state.Used.Contains("hidden"),
            "startup" => state.Opens >= 3 && !startupEnabled,
            "search" => !state.Used.Contains("search"),
            "organize" => state.Launches >= 3 && !state.Used.Contains("organize"),
            "quick" => state.Opens >= 5 && !state.Used.Contains("quick"),
            _ => false
        });
    }
    public void Shown(GuideTopic topic)
    { state.Shown.Add(topic.Id); state.LastShown = clock.GetUtcNow(); shownThisOpen = true; }
    public void Reset() { state.Shown.Clear(); state.Used.Clear(); state.LastShown = null; shownThisOpen = true; }
}
