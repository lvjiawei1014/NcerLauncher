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

public sealed record GuideTopic(string Id, string Title, string Description, string? Page);

public sealed class GuidanceService(GuidanceState state, TimeProvider? clock = null)
{
    private readonly TimeProvider clock = clock ?? TimeProvider.System;
    private bool shownThisOpen;
    public static IReadOnlyList<GuideTopic> Topics { get; } = [
        new("hidden", "隐藏后仍可搜索", "隐藏只收起浏览入口，应用仍可通过搜索打开。在设置的应用管理中可以恢复显示。", "应用管理"),
        new("startup", "登录后随时呼出", "在常规设置中开启“登录 Windows 时启动”，启动器就会在登录后后台常驻。", "常规"),
        new("search", "直接输入，即可搜索", "输入应用名称、拼音或首字母，再按 Enter 打开。按 Esc 清空搜索。", null),
        new("organize", "拖动整理应用", "拖动时图标会让位；在另一图标中央停留 350ms，松手即可创建或移入文件夹。按 Esc 可取消。", null),
        new("quick", "常用设置，一点就到", "点击右下角设置按钮，可调整排序方式、图标大小与名称字号。", null)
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
