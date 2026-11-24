using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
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
            async Task SelectOption(string menuId, string optionId)
            {
                quickSettings.ShowAt(SettingsButton); await Task.Delay(200);
                var sub = quickSettings.Items.OfType<MenuFlyoutSubItem>().Single(item => AutomationProperties.GetAutomationId(item) == "Quick." + menuId);
                var subPeer = FrameworkElementAutomationPeer.CreatePeerForElement(sub);
                ((IExpandCollapseProvider)subPeer.GetPattern(PatternInterface.ExpandCollapse)).Expand();
                await Task.Delay(200);
                var item = sub.Items.OfType<RadioMenuFlyoutItem>().Single(i => AutomationProperties.GetAutomationId(i) == optionId);
                var peer = FrameworkElementAutomationPeer.CreatePeerForElement(item);
                if (peer.GetPattern(PatternInterface.Invoke) is IInvokeProvider invoke) invoke.Invoke();
                else if (peer.GetPattern(PatternInterface.SelectionItem) is ISelectionItemProvider select) select.Select();
                else if (peer.GetPattern(PatternInterface.Toggle) is IToggleProvider toggle) toggle.Toggle();
                else throw new InvalidOperationException("The quick setting has no supported automation pattern: " + optionId);
                await Task.Delay(150); quickSettings.Hide();
                foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(Root.XamlRoot).ToArray())
                    if (popup.Child is MenuFlyoutPresenter) popup.IsOpen = false;
            }
            quickSettings.ShowAt(SettingsButton); await Task.Delay(200);
            checks["QuickSettingsHasCommonOptionsAndMore"] = quickSettings.Items.OfType<MenuFlyoutSubItem>().Select(i => i.Text)
                .SequenceEqual(new[] { "DisplayMode", "SortMode", "IconSize", "NameSize", "Background" }.Select(T))
                && quickSettings.Items.OfType<MenuFlyoutItem>().Any(i => i.Text == T("MoreSettings"));
            var presenter = VisualTreeHelper.GetOpenPopupsForXamlRoot(Root.XamlRoot).Select(p => p.Child).OfType<MenuFlyoutPresenter>().FirstOrDefault();
            if (presenter is not null) await SaveUiSnapshotAsync("quick-settings", presenter);
            quickSettings.Hide();
            var stableTile = AppGrid.Children.FirstOrDefault();
            await SelectOption("Background", "QuickBackground.Translucent");
            checks["QuickBackgroundSelectsTranslucencyWithoutRebuild"] = VM.State.BackgroundMode == BackgroundMode.Translucent
                && ReferenceEquals(stableTile, AppGrid.Children.FirstOrDefault());
            PopulateQuickSettings();
            var backgroundMenu = quickSettings.Items.OfType<MenuFlyoutSubItem>().Single(item => item.Text == T("Background"));
            var backgroundItems = backgroundMenu.Items.OfType<RadioMenuFlyoutItem>().ToArray();
            checks["QuickBackgroundListsThreeModes"] = backgroundItems.Select(item => item.Text).SequenceEqual(BackgroundOptions.Select(option => option.Label));
            checks["QuickBackgroundShowsExactlyOneSelection"] = backgroundItems.Where(item => item.IsChecked).Select(item => item.Text).SequenceEqual([T("Translucent")]);
            await SelectOption("Background", "QuickBackground.SharpWallpaper");
            checks["QuickWallpaperSelectsSharpWithoutRebuild"] = VM.State.BackgroundMode == BackgroundMode.SharpWallpaper && ReferenceEquals(stableTile, AppGrid.Children.FirstOrDefault());
            await SelectOption("Background", "QuickBackground.BlurredWallpaper");
            checks["QuickWallpaperSelectsBlur"] = VM.State.BackgroundMode == BackgroundMode.BlurredWallpaper;
            await SelectOption("IconSize", "QuickIconSize.96");
            checks["QuickIconSizeAppliesImmediately"] = VM.State.IconSize == 96;
            await SelectOption("NameSize", "QuickNameSize.24");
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
