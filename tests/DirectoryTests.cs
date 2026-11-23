using NcerLauncher.Core;
using System.Text.Json;

internal static class DirectoryTests
{
    public static void Run(Action<bool, string> check)
    {
        var emptyState = new LauncherState { Order = ["app"] };
        var emptyLayout = new LayoutService(emptyState);
        string empty = emptyLayout.CreateEmptyFolder("自定义");
        string legacy = emptyLayout.CreateFolder("旧文件夹", "app");
        emptyLayout.MoveInto("app", empty);
        check(emptyLayout.Folder(legacy) is null && emptyLayout.Parent("app") == empty,
            "An application can move into a new empty folder and legacy empty folders are removed");
        emptyLayout.Move("app");
        var restored = JsonSerializer.Deserialize<LauncherState>(JsonSerializer.Serialize(emptyState))!;
        var restoredLayout = new LayoutService(restored);
        restoredLayout.ReconcileCatalog([]);
        check(restored.Order.SequenceEqual([empty]) && restoredLayout.Folder(empty) is { Name: "自定义", Children.Count: 0 },
            "A new empty folder survives moving out its last application, reloading and refreshing the catalog");
        check(VisibilityService.IsVisible(restored, empty, _ => false), "An empty user-created folder is visible");
        restored.Hidden.Add(empty);
        check(!VisibilityService.IsVisible(restored, empty, _ => false), "An explicitly hidden empty folder stays hidden");

        AppEntry Entry(string id, string[] segments, string kind = "UserStartMenu") => new(id, "测试" + id, id)
        { Sources = [new(kind, "C:/" + kind + "/" + string.Join('/', segments) + "/" + id + ".lnk", segments)] };
        var a = Entry("a", ["开发", "SDK", "工具"]);
        var b = Entry("b", ["开发", "编辑器"], "CommonStartMenu");
        var c = Entry("c", ["设计", "工具"]);
        var d = Entry("d", ["设计", "绘图"]);
        var root = new AppEntry("root", "根应用", "root");
        var state = new LauncherState { Order = ["b", "a", "c", "d", "root"] };
        var layout = new LayoutService(state);
        layout.ReconcileCatalog([a]);
        check(state.Order.SequenceEqual(["a"]) && state.Folders.Count == 0, "Single application in source subtree stays at root");
        layout.ReconcileCatalog([a, b, c, d, root]);
        string dev = layout.Parent("a")!, design = layout.Parent("c")!;
        check(dev == layout.Parent("b") && layout.Folder(dev)!.Name == "开发", "Different source subdirectories merge into their top-level group");
        check(layout.Parent("d") == design && dev != design, "Different top-level source groups remain separate");
        check(state.Folders.All(f => f.ParentId is null && f.Children.All(id => layout.Folder(id) is null)), "Scanned folders have only direct application children");
        check(state.Order.Contains("root") && state.Version == 3, "Unsourced applications stay at root and layout upgrades to v3");
        string stable = JsonSerializer.Serialize(state);
        layout.ReconcileCatalog([a, b, c, d, root]);
        check(stable == JsonSerializer.Serialize(state), "Repeated flat catalog reconciliation is idempotent");
        check(!layout.MoveInto(dev, design) && !layout.MoveInto(dev, dev), "Folders cannot move into any folder");
        check(layout.Group(dev, "root") is null && layout.Group("a", "b") is null, "Folders cannot be grouped and folder members cannot create subfolders");
        bool blocked = false;
        try { layout.CreateFolder("不允许", "a"); } catch (InvalidOperationException) { blocked = true; }
        check(blocked, "Creating a folder from an existing folder member is rejected");
        layout.Move("a"); layout.RenameFolder(dev, "常用开发");
        var e = Entry("e", ["开发", "新工具"]);
        layout.ReconcileCatalog([a, b, c, d, e, root]);
        check(layout.Parent("a") is null && layout.Parent("e") == dev && layout.Folder(dev)!.Name == "常用开发", "Manual app placement and renamed source folder survive refresh");
        check(layout.MoveInto("root", design) && layout.Parent("root") == design, "Applications can still move into a folder");
        layout.Move("root"); string custom = layout.CreateFolder("收藏", "root");
        layout.ReconcileCatalog([a, b, c, d, e, root]);
        check(layout.Parent("root") == custom, "Custom single-application folders survive refresh");
        layout.Move("root");
        check(layout.Folder(custom) is null, "Empty folders are removed without touching files");
        var nested = new LauncherState
        {
            Version = 2, SourceLayoutInitialized = true, Order = ["top", "root"], Hidden = ["b"], Aliases = new() { ["a"] = "别名" },
            Folders = [new() { Id = "top", Name = "收藏", Children = ["a", "sub", "d"] },
                new() { Id = "sub", ParentId = "top", Children = ["b", "deep"] },
                new() { Id = "deep", ParentId = "sub", Children = ["c"] }],
            PlacementOverrides = new() { ["b"] = "sub", ["c"] = "deep", ["returning"] = "deep" },
            Pins = new() { ["top"] = new(DateTimeOffset.UtcNow, 1), ["sub"] = new(DateTimeOffset.UtcNow, 2) }
        };
        var migrated = new LayoutService(nested);
        migrated.ReconcileCatalog([a, b, c, d, root]);
        check(nested.Folders.Count == 1 && migrated.Children("top").SequenceEqual(["a", "b", "c", "d"]), "Legacy nested applications flatten in stable depth-first order");
        check(nested.Hidden.Contains("b") && nested.Aliases["a"] == "别名" && nested.Pins.ContainsKey("top"), "Migration preserves hidden apps, app aliases and top-folder pins");
        check(!nested.Pins.ContainsKey("sub") && nested.PlacementOverrides["returning"] == "top", "Removed folder metadata and returning app destinations are normalized");
        stable = JsonSerializer.Serialize(nested); migrated.ReconcileCatalog([a, b, c, d, root]);
        check(stable == JsonSerializer.Serialize(nested), "Legacy custom flattening is stable across subsequent refreshes");
        var returning = Entry("returning", ["其他"]);
        migrated.ReconcileCatalog([a, b, c, d, root, returning]);
        check(migrated.Parent("returning") == "top", "Returning app uses the migrated top-level destination");
        var corrupt = new LauncherState { Order = ["x"], Folders = [new() { Id = "x", Children = ["y"] }, new() { Id = "y", Children = ["x", "a"] }] };
        var repair = new LayoutService(corrupt); repair.Reconcile(["a"]);
        check(corrupt.Folders.Count == 1 && repair.Children("x").SequenceEqual(["a"]), "Cyclic legacy data is repaired before flattening");
        var search = new SearchService(); search.Rebuild([a, b, c, d, root], nested);
        check(search.SearchWithPaths("别名").Single().FolderPath == "收藏", "Search metadata contains a single folder name");
        var directory = Path.Combine(Path.GetTempPath(), "NcerLauncher-flat-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(directory); string file = Path.Combine(directory, "settings.json");
            string original = JsonSerializer.Serialize(new LauncherState { Version = 2, Order = ["a"], IconSize = 88 });
            File.WriteAllText(file, original);
            var store = new StateStore(directory); var loaded = store.Load();
            new LayoutService(loaded).ReconcileCatalog([a]); loaded.NameFontSize = 22; store.Save(loaded);
            check(store.Load().Version == 3 && store.Load().NameFontSize == 22, "Flat layout and name font size survive settings reload");
            check(File.ReadAllText(file + ".pre-flat-backup") == original, "Exact pre-flattening layout backup is retained");
            store.Save(store.Load());
            check(File.ReadAllText(file + ".pre-flat-backup") == original, "Subsequent saves do not overwrite pre-flattening backup");
            loaded.NameFontSize = 200; store.Save(loaded);
            check(store.Load().NameFontSize == 24, "Invalid large font size is clamped on load");
            loaded.NameFontSize = -1; store.Save(loaded);
            check(store.Load().NameFontSize == 10, "Invalid small font size is clamped on load");
        }
        finally { Directory.Delete(directory, true); }
    }
}
