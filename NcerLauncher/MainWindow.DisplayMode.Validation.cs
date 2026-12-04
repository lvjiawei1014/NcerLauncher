using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NcerLauncher.Services;
using System.Text.Json;

namespace NcerLauncher;

public sealed partial class MainWindow
{
    private static TextBlock? FindSearchText(DependencyObject node, string text)
    {
        if (node is TextBlock label && label.Text == text) return label;
        for (int i = 0; i < Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(node); i++)
        {
            var child = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(node, i);
            if (FindSearchText(child, text) is { } match) return match;
        }
        return null;
    }

    private async Task RunDisplayModeValidationAsync()
    {
        if (InteractionDataDirectory is null || !Environment.GetCommandLineArgs().Contains("--validate-display-mode")) return;
        var checks = new Dictionary<string, bool>();
        try
        {
            await Task.Delay(1200);
            SetWindowedMode(true);
            await Task.Delay(400);
            var presenter = (OverlappedPresenter)AppWindow.Presenter;
            checks["BorderlessWindow"] = !presenter.HasTitleBar && !presenter.HasBorder;
            bool HiddenFromTaskbar() => !AppWindow.IsShownInSwitchers &&
                (Native.GetWindowLongPtr(hwnd, -20).ToInt64() & 0x40080L) == 0x80L;
            checks["WindowModeHasNoTaskbarLabel"] = HiddenFromTaskbar();
            checks["WindowModeHasThinOutline"] = WindowOutline.Visibility == Visibility.Visible && WindowOutline.BorderThickness.Left == 1;
            string originalTheme = VM.State.Theme;
            try
            {
                VM.State.Theme = "Light"; ApplyAppearance(); await Task.Delay(100);
                var lightStroke = WindowOutline.BorderBrush;
                await SaveUiSnapshotAsync("window-outline-light");
                VM.State.Theme = "Dark"; ApplyAppearance(); await Task.Delay(100);
                var darkStroke = WindowOutline.BorderBrush;
                checks["OutlineAdaptsToTheme"] = accessibility.HighContrast ||
                    lightStroke is Microsoft.UI.Xaml.Media.SolidColorBrush light &&
                    darkStroke is Microsoft.UI.Xaml.Media.SolidColorBrush dark && light.Color != dark.Color;
                await SaveUiSnapshotAsync("window-outline-dark");
            }
            finally { VM.State.Theme = originalTheme; ApplyAppearance(); }
            checks["NativeFrameStylesRemoved"] = (Native.GetWindowLongPtr(hwnd, -16).ToInt64() & 0x00c40000L) == 0;
            Native.GetWindowRect(hwnd, out var bounds);
            Native.GetClientRect(hwnd, out var client);
            checks["ClientFillsWindowWithoutWhiteFrame"] = bounds.Right - bounds.Left == client.Right && bounds.Bottom - bounds.Top == client.Bottom;
            checks["OutsideClickMonitorInstalled"] = outsideClicks.IsRunning;
            checks["CompactLayout"] = Surface.RowSpacing == 8 && MainRowHeight < 140 && columns >= 3;
            checks["WindowFitsWorkArea"] = AppWindow.Size.Width < DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea.Width;
            checks["PreferenceSaved"] = new Core.StateStore(InteractionDataDirectory).Load().WindowedMode;
            SearchBox.Text = "missing-search-result";
            await Task.Delay(100);
            checks["SearchWorks"] = SearchEmpty.Visibility == Visibility.Visible && SearchList.Visibility == Visibility.Visible;
            SearchBox.Text = "(128+64)/3";
            await Task.Delay(100);
            checks["CalculationDisplayed"] = SearchList.SelectedItem is Core.SearchResult { Title: "64" };
            var calculationRow = (FrameworkElement)SearchList.ContainerFromIndex(0);
            var title = FindSearchText(calculationRow, "64");
            var hint = FindSearchText(calculationRow, T("SearchCopy"));
            double Center(FrameworkElement element) => element.TransformToVisual(calculationRow)
                .TransformPoint(new Windows.Foundation.Point(0, element.ActualHeight / 2)).Y;
            checks["CalculationCentered"] = title is not null && hint is not null &&
                Math.Abs(Center(title) - calculationRow.ActualHeight / 2) <= 1 &&
                Math.Abs(Center(title) - Center(hint)) <= 1;
            SearchBox.Text = "setting:";
            await Task.Delay(120);
            var environmentRow = SearchList.Items.Cast<Core.SearchResult>().Single(r => r.Id == "Environment");
            var environmentContainer = SearchList.ContainerFromItem(environmentRow);
            SearchBox.Text = "PATH";
            await Task.Delay(100);
            checks["EnvironmentResult"] = SearchList.SelectedItem is Core.SearchResult { Id: "Environment", IconId: null };
            checks["RetainsSettingContainer"] = environmentContainer is not null &&
                ReferenceEquals(environmentContainer, SearchList.ContainerFromIndex(0));
            SearchBox.Text = "";
            SetWindowedMode(false);
            await Task.Delay(300);
            checks["FullScreenSwitch"] = AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen && Surface.RowSpacing == 16;
            checks["FullScreenHasNoOutlineOrTaskbarLabel"] = WindowOutline.Visibility == Visibility.Collapsed && HiddenFromTaskbar();
            SetWindowedMode(true);
            await Task.Delay(300);
            var other = new Window { Title = "Display mode focus validation", Content = new TextBlock { Text = "Focus validation" } };
            other.Activate();
            Native.SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(other));
            await Task.Delay(800);
            checks["FocusLossHidesLauncher"] = !Native.IsWindowVisible(hwnd);
            other.Close();
            ShowLauncher();
            await Task.Delay(600);
            checks["ReopensInWindowMode"] = Native.IsWindowVisible(hwnd) && AppWindow.Presenter.Kind == AppWindowPresenterKind.Overlapped;
            checks["ReopenKeepsTaskbarLabelHidden"] = HiddenFromTaskbar();
            Native.GetWindowRect(hwnd, out bounds);
            outsideClicks.CheckPointerDown(new Native.POINT { X = bounds.Left + 100, Y = bounds.Top + 100 });
            await Task.Delay(250);
            checks["InsideClickKeepsLauncherOpen"] = Native.IsWindowVisible(hwnd);
            quickSettings.ShowAt(SettingsButton);
            await Task.Delay(200);
            outsideClicks.CheckPointerDown(new Native.POINT { X = bounds.Left - 10, Y = bounds.Top + 100 });
            await Task.Delay(600);
            checks["OutsideClickWithMenuClosesWithoutFocusChange"] = !Native.IsWindowVisible(hwnd) && !outsideClicks.IsRunning;
            ShowLauncher();
        }
        catch (Exception ex)
        {
            checks["UnexpectedException"] = false;
            File.WriteAllText(Path.Combine(InteractionDataDirectory, "display-mode-error.txt"), ex.ToString());
        }
        File.WriteAllText(Path.Combine(InteractionDataDirectory, "display-mode-results.json"), JsonSerializer.Serialize(checks, new JsonSerializerOptions { WriteIndented = true }));
    }
}
