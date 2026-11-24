using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using NcerLauncher.Core;

namespace NcerLauncher;

public sealed partial class MainWindow
{
    private async Task<Dictionary<string, bool>> VerifyDialogsAsync()
    {
        var checks = new Dictionary<string, bool>();
        // Exercise native ListView ItemClick with isolated data; never move the user's apps.
        var state = new LauncherState
        {
            Order = ["app", "one", "two"],
            Folders = [new() { Id = "one", Name = "同名文件夹", Children = ["existing"] },
                new() { Id = "two", Name = "同名文件夹", Children = ["other"] }]
        };
        var layout = new LayoutService(state);
        var picker = CreateDestinationPicker("app", layout, "测试应用");
        var opened = new TaskCompletionSource();
        picker.Dialog.Opened += (_, _) => opened.TrySetResult();
        var menu = BuildDirectoryMenu(null);
        menu.ShowAt(Root);
        await Task.Delay(200);
        var presenter = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(Root.XamlRoot)
            .Select(p => p.Child).OfType<MenuFlyoutPresenter>().FirstOrDefault();
        checks["ContextMenuUsesSharedGlass"] = presenter?.Background is Microsoft.UI.Xaml.Media.AcrylicBrush || presenter?.Background is Microsoft.UI.Xaml.Media.SolidColorBrush;
        if (presenter is not null) await SaveUiSnapshotAsync("context-menu", presenter);
        var show = ShowLauncherDialogAsync(picker.Dialog);
        menu.Hide();
        try
        {
            await opened.Task.WaitAsync(TimeSpan.FromSeconds(5));
            checks["DialogRetainsModalStateAfterMenuCloses"] = dialogOpen;
            async Task Invoke(UIElement element)
            {
                var peer = FrameworkElementAutomationPeer.CreatePeerForElement(element);
                if (peer?.GetPattern(PatternInterface.Invoke) is not IInvokeProvider invoke) throw new InvalidOperationException("控件未提供调用模式");
                invoke.Invoke(); await Task.Delay(120);
            }
            async Task Enter(string? id)
            {
                var item = picker.List.Items.OfType<FolderDestination>().Single(f => f.Id == id);
                picker.List.ScrollIntoView(item); picker.List.UpdateLayout();
                await Invoke((ListViewItem)picker.List.ContainerFromItem(item));
            }
            await Enter("two");
            checks["DuplicateFolderNamesUseDistinctIds"] = picker.Destination == "two";
            await Enter(null);
            checks["DestinationCanSelectRoot"] = picker.Destination is null;
            await Enter("one");
            checks["NativeItemClickSelectsFlatFolderWithoutCrash"] = picker.Destination == "one" && picker.List.Items.Count == 3;
            checks["BrowsingDoesNotMoveApplication"] = state.Order.Contains("app");
            await SaveUiSnapshotAsync("move-dialog", picker.Dialog);
            var primary = FindPart<Button>(picker.Dialog, "PrimaryButton") ?? throw new InvalidOperationException("未找到移动按钮");
            await Invoke(primary);
            var result = await show.WaitAsync(TimeSpan.FromSeconds(5));
            if (result == ContentDialogResult.Primary) layout.MoveInto("app", picker.Destination);
            checks["ConfirmMovesOnlyToChosenFolder"] = result == ContentDialogResult.Primary && layout.Parent("app") == "one";
            var movingFolder = CreateDestinationPicker("one", layout, "同名文件夹");
            checks["FoldersHaveNoFolderDestinations"] = movingFolder.List.Items.OfType<FolderDestination>().All(f => f.Id is null);
        }
        finally { picker.Dialog.Hide(); await show; }
        checks["DialogStateClearedAfterConfirmation"] = activeDialog is null;

        foreach (var title in new[] { T("Rename"), T("NewFolder") })
        {
            var prompt = Prompt(title, "测试名称");
            try
            {
                await Task.Delay(350);
                if (activeDialog is { } dialog)
                {
                    await SaveUiSnapshotAsync(title == T("Rename") ? "rename-dialog" : "create-folder-dialog", dialog);
                    dialog.Hide();
                }
                checks[title + "CancelReturnsNoValue"] = await prompt.WaitAsync(TimeSpan.FromSeconds(5)) is null;
            }
            finally { activeDialog?.Hide(); }
        }
        checks["NoModalStateLeakedAfterCancel"] = activeDialog is null;
        return checks;
    }
}
