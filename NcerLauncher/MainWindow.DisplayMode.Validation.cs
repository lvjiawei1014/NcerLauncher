using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NcerLauncher.Services;
using System.Text.Json;

namespace NcerLauncher;

public sealed partial class MainWindow
{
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
            checks["SearchWorks"] = EmptyState.Visibility == Visibility.Visible;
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
