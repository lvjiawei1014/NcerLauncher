using System.ComponentModel;
using System.Text.Json;
using NcerLauncher.Core;
using NcerLauncher.Services;

namespace NcerLauncher.ViewModels;
public sealed class LauncherViewModel : INotifyPropertyChanged
{
    private readonly StateStore store;
    private readonly AppCatalog catalog = new();
    private readonly IAppLauncher launcher;
    private readonly string catalogPath;
    public LauncherState State { get; }
    public LayoutService Layout { get; }
    public UsageService Usage { get; }
    public OrderingService Ordering { get; }
    public GuidanceService Guidance { get; }
    public SearchService Search { get; } = new();
    public ImageCache Images { get; } = new();
    public List<AppEntry> Apps { get; private set; } = [];
    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action? Changed;
    private string status = T("DiscoveringApps");
    public string Status { get => status; private set { status = value; PropertyChanged?.Invoke(this, new(nameof(Status))); } }
    public bool IsRefreshing { get; private set; }
    private string contentSnapshot = "";
    private string Snapshot()
    {
        var node = JsonSerializer.SerializeToNode(State)!.AsObject();
        node.Remove(nameof(LauncherState.Guidance));
        node.Remove(nameof(LauncherState.BlurWallpaper));
        node.Remove(nameof(LauncherState.HideWallpaper));
        node.Remove(nameof(LauncherState.TranslucentTintOpacity));
        return node.ToJsonString() + JsonSerializer.Serialize(Apps.OrderBy(a => a.Id));
    }
    public void SaveGuidance()
    {
        try { store.Save(State); }
        catch (Exception ex) { Report(TextError("SaveTipsFailed", ex)); }
    }
    public void SetHidden(string id, bool hidden)
    {
        if (hidden) { State.Hidden.Add(id); Guidance.MarkUsed("hidden"); }
        else State.Hidden.Remove(id);
        Save();
    }
    public LauncherViewModel() : this(null, null, null) { }
    internal LauncherViewModel(string? directory, IAppLauncher? launcher, TimeProvider? clock)
    {
        store = new(directory); Usage = new(directory, clock); this.launcher = launcher ?? catalog;
        State = store.Load(); Layout = new(State); Ordering = new(State); Guidance = new(State.Guidance, clock);
        var cache = catalogPath = Path.Combine(directory ?? StateStore.DataDirectory, "catalog.json");
        try { if (File.Exists(cache)) Apps = JsonSerializer.Deserialize<List<AppEntry>>(File.ReadAllText(cache)) ?? []; } catch { }
        Apps = Apps.Where(AppCatalog.IsDiscovered).Select(LocalizeSystemEntry).ToList();
        MergeManual(); Layout.ReconcileCatalog(Apps); Search.Rebuild(Apps, State);
        Ordering.BeginSession(Apps, Usage.Snapshot(), false);
        Search.SetRanking(id => State.Pins.ContainsKey(id), id => Ordering.Rank(id).Score, id => Ordering.Rank(id).LastUsed);
        contentSnapshot = Snapshot();
        if (store.RecoveryMessage is not null) Status = T(store.RecoveryMessage);
    }

    private static AppEntry LocalizeSystemEntry(AppEntry app)
    {
        var key = AppCatalog.SystemNameKey(app);
        return key is null ? app : app with { Name = T(key) };
    }
    private void MergeManual()
    {
        var map = Apps.ToDictionary(a => a.Id);
        foreach (var app in State.ManualApps) map.TryAdd(app.Id, app);
        Apps = map.Values.ToList();
    }
    public async Task RefreshAsync()
    {
        if (IsRefreshing) return;
        IsRefreshing = true; Status = T("RefreshingApps");
        try
        {
            Apps = (await catalog.EnumerateAsync()).Select(LocalizeSystemEntry).ToList(); MergeManual();
            Layout.ReconcileCatalog(Apps); Save();
            var cache = catalogPath;
            await File.WriteAllTextAsync(cache + ".tmp", JsonSerializer.Serialize(Apps));
            File.Move(cache + ".tmp", cache, true);
            Status = TF("AppCount", Apps.Count(a => !State.Hidden.Contains(a.Id)));
        }
        catch (Exception ex) { Status = TextError("RefreshFailed", ex); }
        finally { IsRefreshing = false; PropertyChanged?.Invoke(this, new(nameof(IsRefreshing))); }
    }
    public AppEntry? Find(string id) => Apps.FirstOrDefault(a => a.Id == id);
    public FolderEntry? Folder(string id) => State.Folders.FirstOrDefault(f => f.Id == id);
    public string Name(string id) => Folder(id)?.Name ?? State.Aliases.GetValueOrDefault(id, Find(id)?.Name ?? T("App"));
    public string FolderName(string id) => Layout.DisplayPath(id);
    public bool IsVisible(string id) => VisibilityService.IsVisible(State, id, child => Find(child) is not null);
    public IReadOnlyList<string> OrderedChildren(string? parent) => Ordering.Order(parent, Layout.Children(parent).Where(IsVisible));
    public IEnumerable<string> VisibleOrder => OrderedChildren(null);
    public bool BeginOrderingSession()
    {
        string before = DisplayOrderSignature();
        int expired = Ordering.BeginSession(Apps, Usage.Snapshot());
        if (expired > 0) { Save(); Status = TF("PinsExpired", expired); }
        return before != DisplayOrderSignature();
    }
    private string DisplayOrderSignature() => string.Join("|", new string?[] { null }.Concat(State.Folders.Select(f => (string?)f.Id)).Select(p => string.Join(",", OrderedChildren(p))));
    public void TogglePin(string id) { Ordering.TogglePin(id, Usage.Snapshot().Now); Save(); }
    public void SetSmartSort(string? parent, bool smart)
    {
        if (smart) Ordering.SetSmart(parent); else Ordering.SetManual(parent);
        Report(smart ? T("SmartSortRestored") : T("ManualSortApplied"));
        Save();
    }
    public void MoveForUser(string id, string? parent, string? before = null, bool reorder = false)
    {
        if (!Layout.CanMove(id, parent) || id == before) return;
        if (reorder)
        {
            if (!Ordering.TryManualMove(Layout, id, parent, before, out string? error)) { if (error is not null) Report(T(error)); return; }
        }
        else if (!Layout.MoveInto(id, parent, before)) return;
        Save();
        if (reorder) Report(T("ManualSortApplied"));
    }
    internal bool CommitDrag(DragCommit command, out string? resultId)
    {
        resultId = null;
        if (!IsVisible(command.Source) || Layout.Parent(command.Source) != command.SourceParent) return false;
        if (command.Action == DragAction.Group)
        {
            if (command.Target is not { } target || !IsVisible(target) || Folder(command.Source) is not null
                || target == command.Source || Layout.Parent(target) is not null) return false;
            resultId = Layout.Group(command.Source, target, T("NewFolder"));
            if (resultId is null) return false;
        }
        else
        {
            if (command.Parent is not null && Folder(command.Parent) is null) return false;
            var current = OrderedChildren(command.Parent).ToList();
            var projected = current.Where(id => id != command.Source).ToList();
            int index = command.Before is null ? projected.Count : projected.IndexOf(command.Before);
            if (index < 0) return false;
            projected.Insert(index, command.Source);
            // Compare within the pin group, since a null anchor means its end.
            bool pinned = State.Pins.ContainsKey(command.Source);
            if (command.Parent == command.SourceParent && current.Where(id => State.Pins.ContainsKey(id) == pinned)
                .SequenceEqual(projected.Where(id => State.Pins.ContainsKey(id) == pinned))) return false;
            if (!Ordering.TryManualMove(Layout, command.Source, command.Parent, command.Before, out string? error))
            { if (error is not null) Report(T(error)); return false; }
            resultId = command.Source;
        }
        Guidance.MarkUsed("organize"); Save();
        return true;
    }
    public void Save()
    {
        Ordering.UpdateCatalog(Apps);
        try { store.Save(State); }
        catch (Exception ex) { Status = TextError("SaveFailed", ex); }
        var snapshot = Snapshot();
        if (snapshot != contentSnapshot)
        {
            contentSnapshot = snapshot;
            Search.Rebuild(Apps, State); Changed?.Invoke();
        }
    }

    internal bool SaveLanguage(string preference)
    {
        var previous = State.UiLanguage;
        State.UiLanguage = UiLanguage.Normalize(preference);
        try { store.Save(State); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            State.UiLanguage = previous;
            Status = TextError("SaveFailed", ex);
            return false;
        }
    }
    public bool Launch(string id)
    {
        try { if (Find(id) is not { } app) return false; launcher.Launch(app); Usage.RecordLaunch(id); Guidance.RecordLaunch(); SaveGuidance(); return true; }
        catch (FileNotFoundException ex) { Status = TextError("AppTargetMissing", ex); return false; }
        catch (Exception ex) { Status = TextError("OpenFailed", ex); return false; }
    }
    public async Task AddAsync(string path)
    {
        var app = await AppCatalog.DescribeManualAsync(path);
        var id = app.Id;
        State.ManualApps.RemoveAll(a => a.Id == id); State.ManualApps.Add(app);
        MergeManual(); Layout.ReconcileCatalog(Apps); Save();
    }
    public void Report(string message) => Status = message;
}
