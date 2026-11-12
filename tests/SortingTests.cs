using System.Diagnostics;
using System.Text.Json;
using NcerLauncher.Core;

internal static class SortingTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
        public void Advance(TimeSpan time) => Now += time;
    }
    public static async Task Run(Action<bool, string> check)
    {
        string directory = Path.Combine(Path.GetTempPath(), "NcerLauncher-sorting-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var clock = new Clock(); var usage = new UsageService(directory, clock);
        try
        {
            usage.RecordLaunch("a");
            check(usage.Snapshot().Score("a") == 1, "Successful launch adds one usage point");
            clock.Advance(TimeSpan.FromSeconds(30)); usage.RecordLaunch("a");
            check(usage.Snapshot().Entries["a"].Score == 1 && usage.Snapshot().Entries["a"].LastLaunchUtc == clock.Now, "Rapid launches deduplicate points but refresh last-use time");
            clock.Advance(TimeSpan.FromSeconds(31)); usage.RecordLaunch("a");
            double original = usage.Snapshot().Score("a");
            clock.Advance(TimeSpan.FromDays(14));
            check(Math.Abs(usage.Snapshot().Score("a") - original / 2) < .000001, "Usage score has fourteen-day half-life");
            await usage.FlushAsync();
            var reloaded = new UsageService(directory, clock);
            check(reloaded.Snapshot().Entries["a"] == usage.Snapshot().Entries["a"], "Usage scores and timestamps survive restart");
            var a = new AppEntry("a", "Note", "C:/third/a.exe");
            var b = new AppEntry("b", "Notebook", "C:/third/b.exe");
            var system = new AppEntry("sys", "计算器", "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App");
            var office = new AppEntry("office", "Office", "Microsoft.OfficePack_8wekyb3d8bbwe!App");
            var state = new LauncherState { Order = ["sys", "b", "a", "office"] };
            var order = new OrderingService(state);
            order.BeginSession([a, b, system, office], usage.Snapshot());
            check(order.Order(null, state.Order).First() == "a", "Used ordinary application outranks unused entries");
            check(order.Order(null, state.Order).Last() == "sys" && !OrderingService.IsSystemApp(office), "Only known built-in packages have lower cold-start priority");
            check(new[] { "windows.immersivecontrolpanel_cw5n1h2txyewy!App", "Microsoft.ScreenSketch_8wekyb3d8bbwe!App", "Microsoft.SecHealthUI_8wekyb3d8bbwe!App" }.All(target => OrderingService.IsSystemApp(new("system", "System", target))), "Settings, Snipping Tool and Windows Security are recognized by exact package family");
            var equalUsedState = new LauncherState { Order = ["sys", "a"] };
            var equalUsedOrder = new OrderingService(equalUsedState);
            equalUsedOrder.BeginSession([a, system], new UsageSnapshot(clock.Now, clock.Now, new Dictionary<string, UsageEntry> { ["a"] = new(1, clock.Now, clock.Now), ["sys"] = new(1, clock.Now, clock.Now) }));
            check(equalUsedOrder.Order(null, equalUsedState.Order).First() == "sys", "Used built-in app is not penalized when usage and recency tie");
            usage.RecordLaunch("b");
            check(order.Rank("b").Score == 0, "Visible session freezes usage ranking");
            order.BeginSession([a, b, system, office], usage.Snapshot());
            check(order.Order(null, state.Order).First() == "b", "Next session incorporates recent usage");
            order.TogglePin("office", clock.Now);
            check(order.Order(null, state.Order).First() == "office", "Pinned unused application precedes frequent applications");
            order.TogglePin("a", clock.Now);
            check(order.Order(null, state.Order).Take(2).SequenceEqual(["office", "a"]), "Pinned entries keep explicit pin order");
            order.SetManual(null);
            check(order.Order(null, state.Order).SequenceEqual(["office", "a", "sys", "b"]), "Manual mode preserves ordinary baseline and pin priority");
            order.SetSmart(null);
            state.Pins.Clear();
            clock.Advance(TimeSpan.FromDays(30) - TimeSpan.FromSeconds(1));
            order.TogglePin("b", clock.Now);
            check(order.BeginSession([a, b, system, office], usage.Snapshot()) == 0, "Newly pinned old application gets full grace period");
            clock.Advance(TimeSpan.FromDays(30) - TimeSpan.FromSeconds(1));
            check(order.BeginSession([a, b, system, office], usage.Snapshot()) == 0, "Pin remains before exact thirty-day boundary");
            clock.Advance(TimeSpan.FromSeconds(1));
            check(order.BeginSession([a, b, system, office], usage.Snapshot()) == 1 && !state.Pins.ContainsKey("b"), "Thirty-day boundary cancels unused pin");
            double beforeReuse = usage.Snapshot().Score("b"); usage.RecordLaunch("b"); order.BeginSession([a, b, system, office], usage.Snapshot());
            check(order.Rank("b").Score > beforeReuse && !state.Pins.ContainsKey("b"), "Reuse increases score without automatically restoring pin");
            order.TogglePin("a", clock.Now); state.ExpireUnusedPins = false; clock.Advance(TimeSpan.FromDays(90));
            check(order.BeginSession([a, b], usage.Snapshot()) == 0 && state.Pins.ContainsKey("a"), "Expiry switch preserves old pins");
            state.ExpireUnusedPins = true; usage.RecordLaunch("a");
            check(order.BeginSession([a, b], usage.Snapshot()) == 0, "Recent launch refreshes pinned inactivity deadline");

            var tree = new LauncherState { Order = ["folder", "sys"], Folders = [new() { Id = "folder", Children = ["a", "b", "hiddenFolder"] }, new() { Id = "hiddenFolder", Children = ["office"] }], Hidden = ["office"] };
            var treeOrder = new OrderingService(tree);
            var snapshot = new UsageSnapshot(clock.Now, clock.Now, new Dictionary<string, UsageEntry> { ["a"] = new(2, clock.Now, clock.Now), ["b"] = new(3, clock.Now, clock.Now), ["office"] = new(100, clock.Now, clock.Now) });
            string baseline = JsonSerializer.Serialize(tree);
            treeOrder.BeginSession([a, b, office, system], snapshot);
            check(treeOrder.Rank("folder").Score == 3, "Folder uses maximum visible descendant score rather than sum");
            check(treeOrder.Order("folder", ["a", "b"]).SequenceEqual(["b", "a"]), "Folder members receive their own usage sorting");
            check(baseline == JsonSerializer.Serialize(tree), "Display projection preserves directory graph and original order");
            treeOrder.SetManual("folder");
            check(!treeOrder.IsSmart("folder") && treeOrder.IsSmart(null), "Directory manual mode is independent from root");
            treeOrder.SetSmart("folder"); check(treeOrder.IsSmart("folder"), "Directory can restore smart sorting");
            var treeLayout = new LayoutService(tree);
            check(treeOrder.TryManualMove(treeLayout, "a", "folder", "b", out _) && treeOrder.Order("folder", ["a", "b"]).SequenceEqual(["a", "b"]) && !treeOrder.IsSmart("folder") && treeOrder.IsSmart(null), "Drag materializes visible order and only switches target directory to manual");
            treeOrder.SetSmart("folder");
            check(treeOrder.Order("folder", ["a", "b"]).SequenceEqual(["b", "a"]), "Restoring smart mode reapplies frozen usage ranking after drag");
            treeOrder.TogglePin("a", clock.Now);
            string beforeRejectedMove = JsonSerializer.Serialize(tree);
            check(!treeOrder.TryManualMove(treeLayout, "b", "folder", "a", out var error) && error is not null && beforeRejectedMove == JsonSerializer.Serialize(tree), "Cross-pin-group reorder is rejected without changing layout");
            check(!treeOrder.TryManualMove(treeLayout, "folder", "hiddenFolder", null, out _), "Manual reorder cannot introduce folder cycles");
            tree.Pins["folder"] = new(clock.Now.AddDays(-40), 1);
            check(treeOrder.BeginSession([a, b, office, system], snapshot) == 0, "Folder descendant launches protect a pinned folder from expiry");

            var search = new SearchService(); search.Rebuild([a, b], state);
            search.SetRanking(id => id == "b", _ => 100, _ => clock.Now);
            check(search.Search("Note").First().Id == "a", "Exact search match precedes pinned prefix match");
            search.Rebuild([a with { Name = "Note Alpha" }, b with { Name = "Note Beta" }], state);
            check(search.Search("Note").First().Id == "b", "Pinned preference breaks equal search match ranks");
            search.SetRanking(_ => false, id => id == "a" ? 10 : 1, _ => clock.Now);
            check(search.Search("Note").First().Id == "a", "Usage score breaks equal unpinned search match ranks");

            var settingsDirectory = Path.Combine(directory, "settings"); var store = new StateStore(settingsDirectory);
            store.Save(tree); _ = store.Load(); string backup = File.ReadAllText(Path.Combine(settingsDirectory, "settings.json.pre-0.3-backup"));
            tree.SmartSortDefault = false; tree.PinExpiryDays = 60; store.Save(tree);
            var loaded = store.Load();
            check(!loaded.SmartSortDefault && loaded.PinExpiryDays == 60 && loaded.Pins.ContainsKey("folder") && loaded.DirectorySmartSort["folder"], "Sorting preferences and pins survive settings reload");
            check(backup == File.ReadAllText(Path.Combine(settingsDirectory, "settings.json.pre-0.3-backup")), "Pre-feature layout backup is not overwritten");

            await usage.FlushAsync(); clock.Advance(TimeSpan.FromMinutes(1)); usage.RecordLaunch("a"); await usage.FlushAsync();
            var usagePath = Path.Combine(directory, "usage.json"); string goodBackup = File.ReadAllText(usagePath + ".bak");
            File.WriteAllText(usagePath, "broken"); var recovered = new UsageService(directory, clock); await recovered.FlushAsync();
            check(recovered.Snapshot().Entries.Count > 0 && File.ReadAllText(usagePath + ".bak") == goodBackup, "Usage recovery preserves last valid backup");
            File.WriteAllText(usagePath, "broken"); File.WriteAllText(usagePath + ".bak", "broken");
            var reset = new UsageService(directory, clock); await reset.FlushAsync();
            var recoveryState = new LauncherState { Pins = new() { ["a"] = new(clock.Now.AddDays(-100), 1) } };
            check(new OrderingService(recoveryState).BeginSession([a], reset.Snapshot()) == 0 && recoveryState.Pins.ContainsKey("a"), "Lost statistics restart grace period instead of clearing old pins");
            var blockedDirectory = Path.Combine(directory, "file-not-directory"); File.WriteAllText(blockedDirectory, "file");
            var blocked = new UsageService(blockedDirectory, clock); blocked.RecordLaunch("a"); await blocked.FlushAsync();
            check(blocked.Snapshot().Score("a") == 1 && blocked.LastError is not null, "Statistics write failures do not reject launch recording");

            var many = Enumerable.Range(0, 500).Select(i => new AppEntry(i.ToString(), "App " + i, "C:/third/" + i + ".exe")).ToArray();
            var largeState = new LauncherState { Order = many.Select(a => a.Id).ToList() }; var largeOrder = new OrderingService(largeState);
            var timer = Stopwatch.StartNew();
            for (int i = 0; i < 100; i++) { largeOrder.BeginSession(many, usage.Snapshot()); _ = largeOrder.Order(null, largeState.Order); }
            double average = timer.Elapsed.TotalMilliseconds / 100;
            Console.WriteLine($"500-app ranking: {average:F3} ms average");
            check(average < 100, "500-application ranking remains below 100 ms");
            await blocked.FlushAsync(); await usage.FlushAsync();
        }
        finally { Directory.Delete(directory, true); }
    }
}
