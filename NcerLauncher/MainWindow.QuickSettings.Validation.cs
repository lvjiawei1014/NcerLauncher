using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using NcerLauncher.Core;

namespace NcerLauncher;

public sealed partial class MainWindow
{
    private async Task<Dictionary<string, bool>> VerifyQuickSettingsAsync()
    {
        var checks = new Dictionary<string, bool>();
        int originalIconSize = VM.State.IconSize, originalFontSize = VM.State.NameFontSize;
        var originalMode = VM.State.BackgroundMode;
        try
        {
            async Task SelectOption(string menuName, string label)
            {
                quickSettings.ShowAt(SettingsButton); await Task.Delay(200);
                var sub = quickSettings.Items.OfType<MenuFlyoutSubItem>().Single(item => item.Text == menuName);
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
                .SequenceEqual(["显示模式", "排序方式", "图标大小", "名称字体大小", "背景显示"]) && quickSettings.Items.OfType<MenuFlyoutItem>().Any(i => i.Text == "更多设置…");
            var presenter = VisualTreeHelper.GetOpenPopupsForXamlRoot(Root.XamlRoot).Select(p => p.Child).OfType<MenuFlyoutPresenter>().FirstOrDefault();
            if (presenter is not null) await SaveUiSnapshotAsync("quick-settings", presenter);
            quickSettings.Hide();
            var stableTile = AppGrid.Children.FirstOrDefault();
            await SelectOption("背景显示", "半透明");
            checks["QuickBackgroundSelectsTranslucencyWithoutRebuild"] = VM.State.BackgroundMode == BackgroundMode.Translucent
                && ReferenceEquals(stableTile, AppGrid.Children.FirstOrDefault());
            PopulateQuickSettings();
            var backgroundMenu = quickSettings.Items.OfType<MenuFlyoutSubItem>().Single(item => item.Text == "背景显示");
            var backgroundItems = backgroundMenu.Items.OfType<RadioMenuFlyoutItem>().ToArray();
            checks["QuickBackgroundListsThreeModes"] = backgroundItems.Select(item => item.Text).SequenceEqual(["模糊", "原图", "半透明"]);
            checks["QuickBackgroundShowsExactlyOneSelection"] = backgroundItems.Where(item => item.IsChecked).Select(item => item.Text).SequenceEqual(["半透明"]);
            await SelectOption("背景显示", "原图");
            checks["QuickWallpaperSelectsSharpWithoutRebuild"] = VM.State.BackgroundMode == BackgroundMode.SharpWallpaper && ReferenceEquals(stableTile, AppGrid.Children.FirstOrDefault());
            await SelectOption("背景显示", "模糊");
            checks["QuickWallpaperSelectsBlur"] = VM.State.BackgroundMode == BackgroundMode.BlurredWallpaper;
            await SelectOption("图标大小", "96 px");
            checks["QuickIconSizeAppliesImmediately"] = VM.State.IconSize == 96;
            await SelectOption("名称字体大小", "24 px");
            checks["QuickNameSizeAppliesImmediately"] = VM.State.NameFontSize == 24 && tiles.Select(t => t.Content).OfType<StackPanel>()
                .All(p => p.Children.OfType<TextBlock>().First().FontSize == 24);
            Root.UpdateLayout();
            // Grid lengths cross the XAML ABI and may round fractional DIPs.
            checks["LargeLabelsFitTheirTileRows"] = AppGrid.RowDefinitions.All(r => r.Height.Value + 1 >= VM.State.IconSize + NameHeight + (WindowedMode ? 12 : 22));
            await SaveUiSnapshotAsync("large-icons-and-labels");
        }
        finally
        {
            // Automation invocation can leave a submenu open after its root flyout closes.
            foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(Root.XamlRoot).ToArray())
                if (popup.Child is MenuFlyoutPresenter) popup.IsOpen = false;
            quickSettings.Hide(); VM.State.IconSize = originalIconSize; VM.State.NameFontSize = originalFontSize; VM.Save();
            SetBackgroundMode(originalMode);
        }
        await Task.Delay(100);
        checks["QuickSettingsLeavesNoOrphanPopup"] = !VisualTreeHelper.GetOpenPopupsForXamlRoot(Root.XamlRoot).Any(p => p.IsOpen && p.Child is MenuFlyoutPresenter);
        return checks;
    }
}
