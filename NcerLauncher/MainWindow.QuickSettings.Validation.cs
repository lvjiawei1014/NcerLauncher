using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace NcerLauncher;

public sealed partial class MainWindow
{
    private async Task<Dictionary<string, bool>> VerifyQuickSettingsAsync()
    {
        var checks = new Dictionary<string, bool>();
        int originalIconSize = VM.State.IconSize, originalFontSize = VM.State.NameFontSize;
        bool originalBlur = VM.State.BlurWallpaper;
        try
        {
            async Task SelectOption(int menuIndex, string label)
            {
                quickSettings.ShowAt(SettingsButton); await Task.Delay(200);
                var sub = (MenuFlyoutSubItem)quickSettings.Items[menuIndex];
                var subPeer = FrameworkElementAutomationPeer.CreatePeerForElement(sub);
                ((IExpandCollapseProvider)subPeer.GetPattern(PatternInterface.ExpandCollapse)).Expand();
                await Task.Delay(200);
                var item = sub.Items.OfType<RadioMenuFlyoutItem>().Single(i => i.Text == label);
                var peer = FrameworkElementAutomationPeer.CreatePeerForElement(item);
                if (peer.GetPattern(PatternInterface.Invoke) is IInvokeProvider invoke) invoke.Invoke();
                else if (peer.GetPattern(PatternInterface.SelectionItem) is ISelectionItemProvider select) select.Select();
                else if (peer.GetPattern(PatternInterface.Toggle) is IToggleProvider toggle) toggle.Toggle();
                else throw new InvalidOperationException("快捷菜单选项不支持自动化选择：" + label);
                await Task.Delay(150); quickSettings.Hide();
                foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(Root.XamlRoot).ToArray())
                    if (popup.Child is MenuFlyoutPresenter) popup.IsOpen = false;
            }
            quickSettings.ShowAt(SettingsButton); await Task.Delay(200);
            checks["QuickSettingsHasCommonOptionsAndMore"] = quickSettings.Items.OfType<MenuFlyoutSubItem>().Select(i => i.Text)
                .SequenceEqual(["排序方式", "图标大小", "名称字体大小", "背景显示"]) && quickSettings.Items.OfType<MenuFlyoutItem>().Any(i => i.Text == "更多设置…");
            var presenter = VisualTreeHelper.GetOpenPopupsForXamlRoot(Root.XamlRoot).Select(p => p.Child).OfType<MenuFlyoutPresenter>().FirstOrDefault();
            if (presenter is not null) await SaveUiSnapshotAsync("quick-settings", presenter);
            quickSettings.Hide();
            var stableTile = AppGrid.Children.FirstOrDefault();
            await SelectOption(3, "原图");
            checks["QuickWallpaperSelectsSharpWithoutRebuild"] = !VM.State.BlurWallpaper && ReferenceEquals(stableTile, AppGrid.Children.FirstOrDefault());
            await SelectOption(3, "模糊");
            checks["QuickWallpaperSelectsBlur"] = VM.State.BlurWallpaper;
            await SelectOption(1, "96 px");
            checks["QuickIconSizeAppliesImmediately"] = VM.State.IconSize == 96;
            await SelectOption(2, "24 px");
            checks["QuickNameSizeAppliesImmediately"] = VM.State.NameFontSize == 24 && tiles.Select(t => t.Content).OfType<StackPanel>()
                .All(p => p.Children.OfType<TextBlock>().First().FontSize == 24);
            Root.UpdateLayout();
            checks["LargeLabelsFitTheirTileRows"] = AppGrid.RowDefinitions.All(r => r.Height.Value >= VM.State.IconSize + NameHeight + 22);
            await SaveUiSnapshotAsync("large-icons-and-labels");
        }
        finally
        {
            // Automation invocation can leave a submenu open after its root flyout closes.
            foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(Root.XamlRoot).ToArray())
                if (popup.Child is MenuFlyoutPresenter) popup.IsOpen = false;
            quickSettings.Hide(); VM.State.IconSize = originalIconSize; VM.State.NameFontSize = originalFontSize; VM.Save();
            SetBlurWallpaper(originalBlur);
        }
        await Task.Delay(100);
        checks["QuickSettingsLeavesNoOrphanPopup"] = !VisualTreeHelper.GetOpenPopupsForXamlRoot(Root.XamlRoot).Any(p => p.IsOpen && p.Child is MenuFlyoutPresenter);
        return checks;
    }
}
