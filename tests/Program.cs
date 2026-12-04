using NcerLauncher.Core;
using System.Diagnostics;
using NcerLauncher.Services;
using System.Runtime.InteropServices;
using System.Text.Json;

int passed = 0;
void Check(bool condition, string description) { if (!condition) throw new Exception(description); Console.WriteLine("PASS " + description); passed++; }
await UnifiedSearchTests.Run(Check);
DirectoryTests.Run(Check);
ActivationTests.Run(Check);
LanguageTests.Run(Check);
DragTests.Run(Check);
GuidanceVisibilityTests.Run(Check);
await SortingTests.Run(Check);
var state = new LauncherState();
var layout = new LayoutService(state);
layout.Reconcile(["a", "b", "c"]);
Check(state.Order.SequenceEqual(["a", "b", "c"]), "Initial ordering");
layout.Move("c", "a"); layout.Reconcile(["a", "b", "c", "d"]);
Check(state.Order.SequenceEqual(["c", "a", "b", "d"]), "Refresh preserves ordering and appends new entries");
var folder = layout.Group("a", "b")!;
Check(state.Folders.Single().Children.SequenceEqual(["b", "a"]) && !state.Order.Contains("a"), "Grouping removes duplicate root entries");
layout.MoveToFolder("c", folder); layout.Move("a");
Check(state.Folders.Single().Children.SequenceEqual(["b", "c"]) && state.Order.Contains("a"), "Move in and out of folder");
layout.Move("c"); Check(state.Folders.Single().Children.Count == 1, "Single-item folder survives");
layout.Move("b"); Check(state.Folders.Count == 0 && !state.Order.Contains(folder), "Empty folder removed");
var fresh = new FolderEntry(); state.Folders.Add(fresh); state.Order.Add(fresh.Id); layout.MoveToFolder("a", fresh.Id);
Check(state.Folders.Contains(fresh) && fresh.Children.Contains("a"), "New empty target survives first insertion");
layout.Reconcile(["b", "c", "d"]);
Check(state.Folders.Count == 0 && !state.Order.Contains("a"), "Removed applications reconciled");
Check(AppIdentity.File("C:/test.exe", "--one") != AppIdentity.File("C:/test.exe", "--two"), "Shortcut arguments distinguish identities");
Check(AppIdentity.File("C:/test.exe", "--name ABC") != AppIdentity.File("C:/test.exe", "--name abc") && AppIdentity.File("C:/TEST.exe") == AppIdentity.File("c:/test.exe"), "Case-sensitive arguments and case-insensitive executable paths");
var search = new SearchService();
var apps = new[] { new AppEntry("a", "记事本", "a"), new AppEntry("b", "Notepad", "b"), new AppEntry("c", "Notepad++", "c") };
state = new(); search.Rebuild(apps, state);
Check(search.Search("记事").Single().Id == "a", "Chinese substring search");
Check(search.Search("jishiben").Single().Id == "a" && search.Search("jsb").Single().Id == "a", "Pinyin and initials search");
Check(search.Search("notepad").Select(a => a.Id).SequenceEqual(["b", "c"]), "Exact match precedes prefix");
state.Hidden.Add("b"); state.Aliases["c"] = "编辑器"; search.Rebuild(apps, state);
Check(search.Search("notepad").Single().Id == "b" && search.Search("bianjiqi").Single().Id == "c", "Hidden applications remain searchable and aliases apply");
Check(search.Search("unmatched").Count == 0 && search.Search(" ").Count == 0, "Empty and no-result search");
string temp = Path.Combine(Path.GetTempPath(), "NcerLauncher-tests-" + Guid.NewGuid().ToString("N"));
try
{
    Check(!state.ShowIconBackground, "Icon background defaults off");
    Check(state.WindowedMode, "New profiles default to window mode");
    state.WindowedMode = true;
    state.HotkeyModifiers = 1; state.HotkeyKey = 32;
    var store = new StateStore(temp);
    Check(store.Load().BackgroundMode == BackgroundMode.Translucent, "New profiles default to translucency");
    store.Save(state);
    Check(store.Load().WindowedMode, "Window mode survives restart");
    state.IconSize = 88; state.ShowIconBackground = true; store.Save(state);
    Check(store.Load().ShowIconBackground, "Icon background preference survives reload");
    Check(store.Load().HotkeyModifiers == 1 && store.Load().HotkeyKey == 32, "Alt Space shortcut survives reload");
    Check(new AppEntry("test", "Icon", "test") { IconLocation = "first.ico,0" } is { } original && original.IconKey != (original with { IconLocation = "second.ico,0" }).IconKey, "Icon resource changes invalidate cached images");
    Check(store.Load().IconSize == 88 && store.Load().Hidden.Contains("b"), "Settings round trip");
    File.WriteAllText(Path.Combine(temp, "settings.json"), "broken");
    Check(store.Load().IconSize == 72 && store.RecoveryMessage is not null, "Corrupt configuration recovers previous backup");
    store.Save(store.Load()); Check(store.Load().IconSize == 72, "Recovery save remains valid");
    string settingsFile = Path.Combine(temp, "settings.json");
    File.WriteAllText(settingsFile, """{"Version":3}""");
    Check(store.Load().WindowedMode, "Configurations without a display preference default to window mode");
    File.WriteAllText(settingsFile, """{"Version":3,"WindowedMode":false}""");
    Check(!store.Load().WindowedMode, "Explicit fullscreen preference is preserved");
    Check(store.Load().BackgroundMode == BackgroundMode.Translucent, "Configurations without a background preference default to translucency");
    Check(store.Load().TranslucentTintOpacity == 75, "Legacy configurations default to 75 percent translucent tint opacity");
    File.WriteAllText(settingsFile, """{"Version":3,"BlurWallpaper":true}""");
    Check(store.Load().BackgroundMode == BackgroundMode.BlurredWallpaper, "Legacy blur wallpaper preference is preserved");
    File.WriteAllText(settingsFile, """{"Version":3,"BlurWallpaper":false}""");
    var wallpaperState = store.Load();
    Check(wallpaperState.BackgroundMode == BackgroundMode.SharpWallpaper, "Legacy sharp wallpaper preference is preserved");
    File.WriteAllText(settingsFile, """{"Version":3,"HideWallpaper":true,"BlurWallpaper":false}""");
    var restored = store.Load();
    Check(restored.BackgroundMode == BackgroundMode.Translucent, "Legacy hidden wallpaper preference maps to translucency");
    File.WriteAllText(settingsFile, """{"Version":3,"HideWallpaper":true,"BlurWallpaper":false,"BackgroundWithoutBlur":true}""");
    restored = store.Load();
    restored.TranslucentTintOpacity = 35;
    store.Save(restored);
    restored = store.Load();
    Check(restored.BackgroundMode == BackgroundMode.Translucent && !restored.BlurWallpaper && restored.Version == 3,
        "Existing translucency survives restart while preserving the wallpaper preference and layout version");
    Check(restored.TranslucentTintOpacity == 35, "Translucent tint opacity survives restart");
    restored.BackgroundMode = BackgroundMode.BlurredWallpaper; store.Save(restored);
    Check(store.Load().BackgroundMode == BackgroundMode.BlurredWallpaper, "Blurred wallpaper preference survives restart");
    restored.BackgroundMode = BackgroundMode.SharpWallpaper; store.Save(restored);
    Check(store.Load().BackgroundMode == BackgroundMode.SharpWallpaper, "Sharp wallpaper preference survives restart");
}
finally { Directory.Delete(temp, true); }
var many = Enumerable.Range(0, 500).Select(i => new AppEntry(i.ToString(), "测试应用 " + i, "app" + i)).ToList();
search.Rebuild(many, new()); var timer = Stopwatch.StartNew();
for (int i = 0; i < 100; i++) search.Search("csyy"); timer.Stop();
Console.WriteLine($"500-app search: {timer.Elapsed.TotalMilliseconds / 100:F3} ms average (100 runs)");
Check(timer.Elapsed.TotalMilliseconds / 100 < 100, "500-app search under 100 ms");
if (args.Contains("--integration"))
{
    var catalog = new AppCatalog(); var installed = await catalog.EnumerateAsync();
    Check(installed.Count > 0 && installed.Select(a => a.Id).Distinct().Count() == installed.Count, "Shell catalog returns unique applications");
    Check(installed.All(AppCatalog.IsDiscovered), "Discovered applications can be reloaded from cache");
    Check(installed.Any(a => a.Sources.Any(s => s.Kind is "UserStartMenu" or "CommonStartMenu")) &&
        installed.Any(a => a.Sources.Any(s => s.Kind == "StoreApp")), "Catalog still discovers start-menu and packaged applications");
    Check(installed.Where(a => a.Sources.Any(s => s.Kind == "StoreApp")).All(a => a.Kind == "Shell" && a.Target.Contains('!')), "Store apps retain packaged launch identities");
    var explorerPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
    var explorerId = AppIdentity.File(explorerPath);
    var computerId = AppIdentity.Hash("shell:MyComputerFolder");
    var recycleBinId = AppIdentity.Hash("shell:RecycleBinFolder");
    var systemIds = new HashSet<string> { explorerId, computerId, recycleBinId };
    bool HasSystemEntries(IEnumerable<AppEntry> entries) => entries
        .Where(a => a.Sources.Any(s => s.Kind == AppEntry.SystemSourceKind)).Select(a => a.Id).ToHashSet().SetEquals(systemIds);
    Check(HasSystemEntries(installed) && HasSystemEntries(await catalog.EnumerateAsync()), "Exactly three system entries have stable identities across refreshes");
    var cached = JsonSerializer.Deserialize<List<AppEntry>>(JsonSerializer.Serialize(installed))!.Where(AppCatalog.IsDiscovered).ToList();
    Check(HasSystemEntries(cached) && cached.Where(a => systemIds.Contains(a.Id)).All(OrderingService.IsSystemApp), "Cached system entries retain their source and sort as system apps");
    Check(cached.Where(a => a.Id == computerId || a.Id == recycleBinId).All(a => a.Kind == AppEntry.ShellFolderKind && a.Location is null),
        "Virtual folders keep a Shell target and have no file location");
    search.Rebuild(cached, new LauncherState());
    Check(new[] { ("我的电脑", computerId), ("This PC", computerId), ("资源管理器", explorerId), ("Explorer", explorerId), ("Recycle Bin", recycleBinId) }
        .All(pair => search.Search(pair.Item1).Any(a => a.Id == pair.Item2)), "System entries are searchable by their alternate names after cache reload");
    var startMenuSource = new AppSource("UserStartMenu", @"C:\Shortcuts\Explorer.lnk", ["System Tools"]);
    var existingExplorer = new AppEntry(explorerId, "Explorer shortcut", startMenuSource.ShortcutPath, "Shortcut", explorerPath) { Sources = [startMenuSource] };
    var existingCatalog = new Dictionary<string, AppEntry> { [explorerId] = existingExplorer };
    AppCatalog.AddSystemEntries(existingCatalog);
    Check(existingCatalog.Count == 3 && existingCatalog[explorerId].Target == existingExplorer.Target &&
        existingCatalog[explorerId].PreferredSource == startMenuSource, "An existing Explorer shortcut keeps its ID, launch target and source layout");
    Check(cached.Single(a => a.Id == explorerId).RegisteredAppId == AppCatalog.ExplorerAppId &&
        existingCatalog[explorerId].RegisteredAppId == AppCatalog.ExplorerAppId,
        "Explorer retains the Windows Jump List ID in cached and merged catalog entries");
    Check((await AppCatalog.DescribeManualAsync(explorerPath)).Id == explorerId, "Manually added Explorer shares the system entry's identity");
    try
    {
        var upgradeStore = new StateStore(temp);
        var upgradeState = new LauncherState();
        var upgradeLayout = new LayoutService(upgradeState);
        upgradeLayout.ReconcileCatalog([existingExplorer]);
        var destination = upgradeLayout.CreateEmptyFolder("Existing folder");
        upgradeLayout.MoveToFolder(explorerId, destination);
        upgradeState.Pins[explorerId] = new(DateTimeOffset.UtcNow, 1);
        upgradeState.Hidden.Add(explorerId);
        upgradeStore.Save(upgradeState);

        var reloaded = upgradeStore.Load();
        upgradeLayout = new LayoutService(reloaded);
        upgradeLayout.ReconcileCatalog(cached);
        Check(upgradeLayout.Parent(explorerId) == destination && reloaded.Pins.ContainsKey(explorerId) && reloaded.Hidden.Contains(explorerId),
            "Explorer keeps its previous placement, pin and hidden state when upgrading");
        foreach (var id in systemIds) reloaded.Hidden.Add(id);
        upgradeStore.Save(reloaded);
        reloaded = upgradeStore.Load();
        bool AppExists(string id) => cached.Any(a => a.Id == id);
        Check(systemIds.All(id => !VisibilityService.IsVisible(reloaded, id, AppExists)), "All three system entries remain hidden after restart");
        foreach (var id in systemIds) reloaded.Hidden.Remove(id);
        Check(systemIds.All(id => VisibilityService.IsVisible(reloaded, id, AppExists)), "All three system entries can be restored");
    }
    finally { Directory.Delete(temp, true); }
    bool failed = false;
    try { catalog.Launch(new AppEntry("missing", "Missing", Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".exe"), "File")); }
    catch (FileNotFoundException) { failed = true; }
    Check(failed, "Missing executable fails without launching");
    string link = Path.Combine(Path.GetTempPath(), "NcerLauncher-test-" + Guid.NewGuid() + ".lnk");
    try
    {
        await Sta.Run(() =>
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
            dynamic shortcut = shell.CreateShortcut(link);
            try { shortcut.TargetPath = Environment.ProcessPath; shortcut.Arguments = "--name ABC"; shortcut.Save(); }
            finally { Marshal.FinalReleaseComObject(shortcut); Marshal.FinalReleaseComObject(shell); }
            return true;
        });
        var manual = await AppCatalog.DescribeManualAsync(link);
        Check(manual.Id == AppIdentity.File(Environment.ProcessPath!, "--name ABC") && manual.Target == link, "Manual shortcut preserves launch arguments and canonical identity");
    }
    finally { File.Delete(link); }
    Console.WriteLine($"Shell catalog: {installed.Count} applications");
}
Console.WriteLine($"{passed} checks passed.");
