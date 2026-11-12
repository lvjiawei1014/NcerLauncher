using NcerLauncher.Core;
using System.Text.Json;

internal static class DirectoryTests
{
    public static void Run(Action<bool, string> check)
    {
        AppEntry Entry(string id, string[] segments, string kind = "UserStartMenu") => new(id, "测试" + id, id)
        { Sources = [new(kind, "C:/" + kind + "/" + string.Join('/', segments) + "/" + id + ".lnk", segments)] };
        var a = Entry("a", ["开发", "SDK", "工具"]);
        var singles = new LauncherState();
        var singleLayout = new LayoutService(singles);
        singleLayout.ReconcileCatalog([a]);
        check(singles.Order.SequenceEqual(["a"]) && singles.Folders.Count == 0, "Single application in nested source directory appears at root");
        var partner = Entry("partner", ["开发", "SDK", "工具"], "CommonStartMenu");
        singleLayout.ReconcileCatalog([a, partner]);
        check(singleLayout.Parent("a") is not null && singleLayout.Parent("a") == singleLayout.Parent("partner"), "Second application restores source directory across user/public menus");
        singleLayout.ReconcileCatalog([a]);
        check(singleLayout.Parent("a") is null && singles.Folders.Count == 0, "Source folder shrinks to one application without leaving empty ancestors");
        var custom = singleLayout.CreateFolder("收藏", "a");
        singleLayout.ReconcileCatalog([a]);
        check(singleLayout.Parent("a") == custom, "Explicit custom single-item folder is retained");
        var b = Entry("b", ["开发", "SDK", "工具"], "CommonStartMenu");
        var c = Entry("c", ["设计", "工具"]);
        void Catalog(LayoutService target, IEnumerable<AppEntry> entries)
        {
            var list = entries.ToList();
            if (list.Any(a => a.Id == "c")) list.Add(Entry("cc", ["设计", "工具"]));
            target.ReconcileCatalog(list);
        }
        var root = new AppEntry("root", "根应用", "root");
        var state = new LauncherState { Order = ["b", "a", "c", "root"] };
        var layout = new LayoutService(state);
        Catalog(layout, [a, b, c, root]);
        check(layout.DisplayPath("a") == "开发 / SDK / 工具" && layout.Parent("a") == layout.Parent("b"), "Three-level source tree merges user/common directories");
        check(layout.Parent("c") != layout.Parent("a") && state.Order.Contains("root"), "Same leaf name under different paths remains separate; unsourced apps stay at root");
        check(layout.Children(layout.Parent("a")).SequenceEqual(["b", "a"]), "Migration preserves relative app order inside source groups");
        check(state.Version == 2 && state.SourceLayoutInitialized, "Source layout initialized as version two");
        var snapshot = JsonSerializer.Serialize(state);
        Catalog(layout, [a, b, c, root]);
        check(snapshot == JsonSerializer.Serialize(state), "Repeated source refresh is idempotent");
        var multi = Entry("multi", ["公共"], "CommonStartMenu") with { Sources = [new("CommonStartMenu", "C:/a.lnk", ["公共"]), new("UserStartMenu", "C:/z.lnk", ["用户Z"]), new("UserStartMenu", "C:/b.lnk", ["用户B"]), new("AppsFolder", "Shell", [])] };
        check(multi.PreferredSource!.DirectorySegments.SequenceEqual(["用户B"]), "Source priority is user before common, then stable path order");
        var leaf = layout.Parent("a")!; var top = layout.Ancestors("a")[0].Id;
        check(!layout.MoveInto(top, leaf) && !layout.MoveInto(top, top), "Folder cannot move into itself or a descendant");
        check(layout.DisplayPath("b") == "开发 / SDK / 工具", "Rejected cycle leaves tree unchanged");
        layout.Move("a"); layout.RenameFolder(leaf, "常用工具");
        var d = Entry("d", ["开发", "SDK", "工具"]);
        Catalog(layout, [a, b, c, d, root]);
        check(layout.Parent("a") is null && layout.Parent("d") == leaf && layout.Folder(leaf)!.Name == "常用工具", "Manual move and rename survive; new apps join original source directory");
        var changed = b with { Sources = [new("UserStartMenu", "C:/New/b.lnk", ["新目录"])] };
        Catalog(layout, [a, changed, c, d, root]);
        check(layout.Parent("b") is null, "Untouched apps follow changed source paths");
        var destination = layout.Parent("c")!;
        check(layout.MoveInto(leaf, destination), "Source folders can be manually nested elsewhere");
        Catalog(layout, [a, changed, c, d, root]);
        check(layout.DisplayPath("d") == "设计 / 工具 / 常用工具", "Manual folder placement survives refresh");
        var search = new SearchService(); search.Rebuild([a, changed, c, d, root], state);
        check(search.SearchWithPaths("测试d").Single().FolderPath == "设计 / 工具 / 常用工具", "Search returns current complete folder path");
        layout.Move("d");
        check(layout.Folder(leaf) is null && state.PlacementOverrides.ContainsKey("d"), "Empty folder removed without losing app manual override");
        var e = Entry("e", ["开发", "SDK", "工具"]);
        Catalog(layout, [a, changed, c, d, e, root]);
        check(layout.DisplayPath("e") == "设计 / 工具 / 常用工具" && layout.Parent("d") is null, "Recreated source folder retains renamed and moved presentation");
        layout.MoveInto("e", destination, "c");
        check(layout.Children(destination).Take(2).SequenceEqual(["e", "c"]), "Nested reordering preserves sibling insertion position");
        var old = new LauncherState { Order = ["custom", "a"], Folders = [new() { Id = "custom", Name = "我的收藏", Children = ["b"] }], Hidden = ["a"], Aliases = new() { ["b"] = "别名" } };
        new LayoutService(old).ReconcileCatalog([a, b]);
        check(old.Folders.Single(f => f.Id == "custom").Children.SequenceEqual(["b"]) && old.Hidden.Contains("a") && old.Aliases["b"] == "别名", "Migration preserves custom folders, hidden state and aliases");
        var returning = new LauncherState { SourceLayoutInitialized = true, Order = ["custom"], Folders = [new() { Id = "custom", Children = ["a"] }], PlacementOverrides = new() { ["b"] = "custom" } };
        var returningLayout = new LayoutService(returning); returning.PlacementOverrides["a"] = "custom"; returningLayout.ReconcileCatalog([a, b]);
        check(returningLayout.Parent("b") == "custom", "Returning apps restore their persisted manual destination");
        var corrupted = new LauncherState { Order = ["x"], Folders = [new() { Id = "x", Children = ["y"] }, new() { Id = "y", Children = ["x", "a"] }] };
        var repair = new LayoutService(corrupted); repair.Reconcile(["a"]);
        check(repair.Ancestors("a").Count == 2 && !repair.Folder("y")!.Children.Contains("x"), "Invalid persisted cycle is normalized safely");
        var directory = Path.Combine(Path.GetTempPath(), "NcerLauncher-migration-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(directory); var file = Path.Combine(directory, "settings.json");
            string original = JsonSerializer.Serialize(new LauncherState { Order = ["a"], IconSize = 88 }); File.WriteAllText(file, original);
            var store = new StateStore(directory); var loaded = store.Load(); new LayoutService(loaded).ReconcileCatalog([a]); store.Save(loaded);
            check(File.ReadAllText(file + ".v1-backup") == original && store.Load().Version == 2, "Migration retains independent exact v1 backup and reloads v2");
            string backup = File.ReadAllText(file + ".v1-backup"); store.Save(store.Load());
            check(File.ReadAllText(file + ".v1-backup") == backup, "Normal saves never overwrite migration backup");
        }
        finally { Directory.Delete(directory, true); }
    }
}

