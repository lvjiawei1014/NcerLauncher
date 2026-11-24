using System.Text.Json;
using NcerLauncher.Core;
using NcerLauncher.ViewModels;

namespace NcerLauncher;

public sealed partial class MainWindow
{
    private sealed class DiagnosticLauncher(bool fail) : IAppLauncher
    {
        public void Launch(AppEntry app) { if (fail) throw new IOException("模拟启动失败"); }
    }
    private async Task<Dictionary<string, bool>> VerifySortingIntegrationAsync()
    {
        var checks = new Dictionary<string, bool>();
        string directory = Path.Combine(Path.GetTempPath(), "NcerLauncher-vm-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            AppEntry Make(string id) => new(id, id, "C:/third/" + id + ".exe") { Sources = [new("UserStartMenu", "C:/Start/" + id + ".lnk", [])] };
            var store = new StateStore(directory);
            store.Save(new LauncherState { Version = 2, SourceLayoutInitialized = true, Order = ["a", "b"] });
            await File.WriteAllTextAsync(Path.Combine(directory, "catalog.json"), JsonSerializer.Serialize(new[] { Make("a"), Make("b") }));
            var failed = new LauncherViewModel(directory, new DiagnosticLauncher(true), null);
            checks["FailedLaunchDoesNotRecordUsage"] = !failed.Launch("a") && failed.Usage.Snapshot().Entries.Count == 0;
            await failed.Usage.FlushAsync();
            var vm = new LauncherViewModel(directory, new DiagnosticLauncher(false), null);
            int changes = 0; vm.Changed += () => ++changes;
            bool launched = vm.Launch("b");
            checks["SuccessfulLaunchRecordsWithoutLayoutRebuild"] = launched && vm.Usage.Snapshot().Score("b") > 0 && changes == 0;
            vm.SetHidden("b", true);
            checks["HiddenAppCanSearchAndLaunch"] = vm.Search.Search("b").Any(a => a.Id == "b") && vm.Launch("b");
            vm.SetHidden("b", false);
            checks["UsageDoesNotReorderVisibleSession"] = vm.VisibleOrder.SequenceEqual(["a", "b"]);
            checks["NextOpenReordersWithoutMovingSourceEntries"] = vm.BeginOrderingSession() && vm.VisibleOrder.SequenceEqual(["b", "a"]) && vm.State.Order.SequenceEqual(["a", "b"]);
            vm.TogglePin("a");
            checks["PinActionPromotesItem"] = vm.VisibleOrder.First() == "a";
            vm.MoveForUser("b", null, "a", true);
            checks["CrossGroupDragGivesReadableFeedback"] = vm.Status == T("PinGroupMismatch") && vm.Ordering.IsSmart(null);
            vm.TogglePin("a"); vm.MoveForUser("a", null, "b", true);
            checks["DragSelectsManualModeAndKeepsChosenPosition"] = !vm.Ordering.IsSmart(null) && vm.VisibleOrder.SequenceEqual(["a", "b"]);
            vm.SetSmartSort(null, true);
            checks["MenuRestoresSmartOrder"] = vm.VisibleOrder.SequenceEqual(["b", "a"]);
            checks["RestoringSmartSortReplacesManualStatus"] = vm.Status == T("SmartSortRestored");
            vm.SetSmartSort(null, false);
            checks["SelectingManualSortUpdatesStatus"] = vm.Status == T("ManualSortApplied");
            vm.SetSmartSort(null, true);
            await vm.Usage.FlushAsync();
            var restarted = new LauncherViewModel(directory, new DiagnosticLauncher(false), null);
            checks["RestartRetainsSmartUsagePreferences"] = restarted.VisibleOrder.First() == "b" && restarted.Ordering.IsSmart(null);
            await restarted.Usage.FlushAsync();
        }
        finally { Directory.Delete(directory, true); }
        return checks;
    }
}
