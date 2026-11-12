namespace NcerLauncher.Core;

public sealed class OrderingService(LauncherState state)
{
    public const string RootKey = "$root";
    private Dictionary<string, AppEntry> apps = [];
    private readonly Dictionary<string, ItemRank> ranks = [];
    private UsageSnapshot usage = new(DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, new Dictionary<string, UsageEntry>());
    public sealed record ItemRank(double Score, DateTimeOffset LastUsed, bool SystemApp);
    public bool IsSmart(string? parent) => state.DirectorySmartSort.GetValueOrDefault(parent ?? RootKey, state.SmartSortDefault);
    public void UpdateCatalog(IEnumerable<AppEntry> catalog) { apps = catalog.ToDictionary(a => a.Id); ranks.Clear(); }
    public int BeginSession(IEnumerable<AppEntry> catalog, UsageSnapshot snapshot, bool expirePins = true)
    {
        usage = snapshot; UpdateCatalog(catalog);
        if (!expirePins || !state.ExpireUnusedPins) return 0;
        int removed = 0;
        foreach (var (id, pin) in state.Pins.ToArray())
        {
            DateTimeOffset last = new[] { pin.PinnedUtc, Rank(id).LastUsed, usage.HistoryStartedUtc }.Max();
            if (usage.Now - last >= TimeSpan.FromDays(state.PinExpiryDays)) { state.Pins.Remove(id); ++removed; }
        }
        return removed;
    }
    public ItemRank Rank(string id)
    {
        if (ranks.TryGetValue(id, out var known)) return known;
        if (apps.TryGetValue(id, out var app)) return ranks[id] = new(usage.Score(id), usage.Entries.GetValueOrDefault(id)?.LastLaunchUtc ?? DateTimeOffset.MinValue, IsSystemApp(app));
        // Guard damaged graphs in addition to LayoutService's normal repair.
        ranks[id] = new(0, DateTimeOffset.MinValue, false);
        var children = state.Folders.FirstOrDefault(f => f.Id == id)?.Children.Where(c => IsVisible(c, [])).Select(Rank).ToArray() ?? [];
        return ranks[id] = new(children.Length == 0 ? 0 : children.Max(c => c.Score), children.Length == 0 ? DateTimeOffset.MinValue : children.Max(c => c.LastUsed), children.Length > 0 && children.All(c => c.SystemApp));
    }
    private bool IsVisible(string id, HashSet<string> seen)
    {
        if (!seen.Add(id) || state.Hidden.Contains(id)) return false;
        if (apps.ContainsKey(id)) return true;
        return state.Folders.FirstOrDefault(f => f.Id == id)?.Children.Any(c => IsVisible(c, seen)) == true;
    }
    public IReadOnlyList<string> Order(string? parent, IEnumerable<string> entries)
    {
        var items = entries.Select((id, index) => new { Id = id, Index = index, Pinned = state.Pins.ContainsKey(id), PinOrder = state.Pins.GetValueOrDefault(id)?.Order ?? long.MaxValue, Rank = Rank(id) });
        var ordered = items.OrderByDescending(e => e.Pinned).ThenBy(e => e.Pinned ? e.PinOrder : long.MaxValue);
        if (IsSmart(parent)) return ordered.ThenByDescending(e => e.Pinned ? 0 : e.Rank.Score).ThenByDescending(e => e.Pinned ? DateTimeOffset.MinValue : e.Rank.LastUsed).ThenBy(e => !e.Pinned && e.Rank.LastUsed == DateTimeOffset.MinValue && e.Rank.SystemApp).ThenBy(e => e.Index).Select(e => e.Id).ToArray();
        return ordered.ThenBy(e => e.Index).Select(e => e.Id).ToArray();
    }
    public void TogglePin(string id, DateTimeOffset now)
    {
        if (!state.Pins.Remove(id)) state.Pins[id] = new(now, state.Pins.Values.Select(p => p.Order).DefaultIfEmpty(0).Max() + 1);
    }
    public void SetManual(string? parent) => state.DirectorySmartSort[parent ?? RootKey] = false;
    public void SetSmart(string? parent) => state.DirectorySmartSort[parent ?? RootKey] = true;
    public bool TryManualMove(LayoutService layout, string id, string? parent, string? before, out string? error)
    {
        error = null;
        if (!layout.CanMove(id, parent) || id == before || (before is not null && !layout.Children(parent).Contains(before))) return false;
        if (before is not null && state.Pins.ContainsKey(before) != state.Pins.ContainsKey(id))
        { error = "置顶项和普通项分别排序，请先置顶或取消置顶。"; return false; }
        var children = layout.Children(parent);
        var visible = Order(parent, children.Where(c => IsVisible(c, []))).ToArray();
        var hidden = children.Except(visible).ToArray();
        children.Clear(); children.AddRange(visible); children.AddRange(hidden);
        if (!layout.MoveInto(id, parent, before)) return false;
        SetManual(parent);
        if (state.Pins.ContainsKey(id))
        {
            long position = 0;
            foreach (var child in layout.Children(parent)) if (state.Pins.TryGetValue(child, out var pin)) state.Pins[child] = pin with { Order = ++position };
        }
        ranks.Clear();
        return true;
    }
    public static bool IsSystemApp(AppEntry app)
    {
        string family = app.Target.Split('!')[0];
        string[] builtIn = ["windows.immersivecontrolpanel", "Microsoft.ScreenSketch", "Microsoft.SecHealthUI", "Microsoft.Windows.DevHome", "Microsoft.WindowsCalculator", "Microsoft.WindowsCamera", "Microsoft.WindowsNotepad", "Microsoft.Paint", "Microsoft.MSPaint", "Microsoft.Windows.Photos", "Microsoft.WindowsStore", "Microsoft.GetHelp", "Microsoft.Getstarted", "Microsoft.WindowsFeedbackHub", "Microsoft.WindowsAlarms", "Microsoft.WindowsSoundRecorder", "Microsoft.WindowsMaps", "Microsoft.People", "Microsoft.YourPhone", "Microsoft.WindowsTerminal", "Microsoft.ZuneMusic", "Microsoft.ZuneVideo", "microsoft.windowscommunicationsapps", "Microsoft.BingWeather", "Microsoft.BingNews", "Microsoft.DesktopAppInstaller"];
        if (app.Kind == "Shell" && builtIn.Any(p => family.StartsWith(p + "_", StringComparison.OrdinalIgnoreCase))) return true;
        string[] tools = ["Administrative Tools", "System Tools", "Windows Tools", "Windows Accessories", "Windows Accessibility", "Windows 管理工具", "Windows 系统", "Windows 附件", "Windows 轻松使用"];
        if (app.Sources.Any(s => s.DirectorySegments.Any(d => tools.Contains(d, StringComparer.OrdinalIgnoreCase)))) return true;
        try
        {
            string target = Path.GetFullPath(app.Location ?? app.Target);
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            return windows.Length > 0 && new[] { "System32", "SysWOW64" }.Any(d => target.StartsWith(Path.Combine(windows, d) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }
}

