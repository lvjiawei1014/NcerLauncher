using System.ComponentModel;
using System.Text.Json;
using NcerLauncher.Core;
using NcerLauncher.Services;

namespace NcerLauncher.ViewModels;
public sealed class LauncherViewModel : INotifyPropertyChanged
{
    private readonly StateStore store = new();
    private readonly AppCatalog catalog = new();
    public LauncherState State { get; }
    public LayoutService Layout { get; }
    public SearchService Search { get; } = new();
    public ImageCache Images { get; } = new();
    public List<AppEntry> Apps { get; private set; } = [];
    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action? Changed;
    private string status = "正在发现应用…";
    public string Status { get => status; private set { status = value; PropertyChanged?.Invoke(this, new(nameof(Status))); } }
    public bool IsRefreshing { get; private set; }
    public LauncherViewModel()
    {
        State = store.Load(); Layout = new(State);
        var cache = Path.Combine(StateStore.DataDirectory, "catalog.json");
        try { if (File.Exists(cache)) Apps = JsonSerializer.Deserialize<List<AppEntry>>(File.ReadAllText(cache)) ?? []; } catch { }
        MergeManual(); Search.Rebuild(Apps, State);
        if (store.RecoveryMessage is not null) Status = store.RecoveryMessage;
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
        IsRefreshing = true; Status = "正在刷新应用…";
        try
        {
            Apps = (await catalog.EnumerateAsync()).ToList(); MergeManual();
            Layout.ReconcileCatalog(Apps); Save();
            var cache = Path.Combine(StateStore.DataDirectory, "catalog.json");
            await File.WriteAllTextAsync(cache + ".tmp", JsonSerializer.Serialize(Apps));
            File.Move(cache + ".tmp", cache, true);
            Status = $"{Apps.Count(a => !State.Hidden.Contains(a.Id))} 个应用";
        }
        catch (Exception ex) { Status = "刷新失败，保留原有列表：" + ex.Message; }
        finally { IsRefreshing = false; Changed?.Invoke(); }
    }
    public AppEntry? Find(string id) => Apps.FirstOrDefault(a => a.Id == id);
    public FolderEntry? Folder(string id) => State.Folders.FirstOrDefault(f => f.Id == id);
    public string Name(string id) => Folder(id)?.Name ?? State.Aliases.GetValueOrDefault(id, Find(id)?.Name ?? "应用");
    public string FolderName(string id) => Layout.DisplayPath(id);
    public bool IsVisible(string id) => Folder(id) is { } f ? f.Children.Any(IsVisible) : Find(id) is not null && !State.Hidden.Contains(id);
    public IEnumerable<string> VisibleOrder => State.Order.Where(IsVisible);
    public void Save()
    {
        try { store.Save(State); }
        catch (Exception ex) { Status = "保存失败：" + ex.Message; }
        Search.Rebuild(Apps, State); Changed?.Invoke();
    }
    public bool Launch(string id)
    {
        try { if (Find(id) is not { } app) return false; catalog.Launch(app); return true; }
        catch (Exception ex) { Status = "无法打开：" + ex.Message; return false; }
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
