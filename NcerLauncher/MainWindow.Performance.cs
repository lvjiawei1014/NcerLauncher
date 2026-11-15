using System.Diagnostics;
using System.Text.Json;
using Microsoft.UI.Xaml.Media;
using NcerLauncher.Core;
using NcerLauncher.Services;

namespace NcerLauncher;
public sealed partial class MainWindow
{
    private int renderRebuildCount, iconCreateCount, imageDecodeCount, wallpaperLookupCount;
    private bool benchmarkStarted;
    private readonly List<object> transitionTrace = [];
    internal async Task SaveUiSnapshotAsync(string name, Microsoft.UI.Xaml.UIElement? element = null)
    {
        var argument = Environment.GetCommandLineArgs().FirstOrDefault(a => a.StartsWith("--benchmark-output="));
        if (argument is null) return;
        var directory = Path.GetDirectoryName(Path.GetFullPath(argument["--benchmark-output=".Length..]))!;
        Directory.CreateDirectory(directory);
        var capture = new Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap();
        await capture.RenderAsync(element ?? Root);
        var pixels = await capture.GetPixelsAsync();
        var folder = await Windows.Storage.StorageFolder.GetFolderFromPathAsync(directory);
        var file = await folder.CreateFileAsync(name + ".png", Windows.Storage.CreationCollisionOption.ReplaceExisting);
        using var stream = await file.OpenAsync(Windows.Storage.FileAccessMode.ReadWrite);
        var encoder = await Windows.Graphics.Imaging.BitmapEncoder.CreateAsync(Windows.Graphics.Imaging.BitmapEncoder.PngEncoderId, stream);
        using var reader = Windows.Storage.Streams.DataReader.FromBuffer(pixels);
        var bytes = new byte[pixels.Length]; reader.ReadBytes(bytes);
        encoder.SetPixelData(Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied, (uint)capture.PixelWidth, (uint)capture.PixelHeight, 96, 96, bytes);
        await encoder.FlushAsync();
    }
    private async Task ReportBackgroundStartupAsync()
    {
        if (!Environment.GetCommandLineArgs().Contains("--benchmark-background")) return;
        var argument = Environment.GetCommandLineArgs().FirstOrDefault(a => a.StartsWith("--benchmark-output="));
        string path = argument is null ? Path.Combine(StateStore.DataDirectory, "background-startup.json") : argument["--benchmark-output=".Length..];
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(new { Hidden = !Native.IsWindowVisible(hwnd), State = transition.State.ToString(), AppWindow.IsShownInSwitchers, ExtendedStyle = Native.GetWindowLongPtr(hwnd, -20).ToInt64(), RootLoaded = loaded }, new JsonSerializerOptions { WriteIndented = true }));
    }
    private async Task RunReopenBenchmarkAsync()
    {
        if (benchmarkStarted || !Environment.GetCommandLineArgs().Contains("--benchmark-reopen")) return;
        benchmarkStarted = true;
        await Task.Delay(2000);
        var results = new List<object>();
        bool footerInsetStable = true;
        for (int i = 0; i < 10; i++)
        {
            HideLauncher(); await transition.Completion; await Task.Delay(40);
            int rebuilds = renderRebuildCount, icons = iconCreateCount, decodes = imageDecodeCount, lookups = wallpaperLookupCount;
            var nextFrame = new TaskCompletionSource<double>();
            var timer = Stopwatch.StartNew();
            EventHandler<object>? handler = null;
            handler = (_, _) => { CompositionTarget.Rendering -= handler; nextFrame.TrySetResult(timer.Elapsed.TotalMilliseconds); };
            CompositionTarget.Rendering += handler;
            ShowLauncher(); double showCallMs = timer.Elapsed.TotalMilliseconds;
            await Task.WhenAny(nextFrame.Task, Task.Delay(1200));
            Root.UpdateLayout();
            footerInsetStable &= Math.Abs(StatusText.TransformToVisual(Root).TransformPoint(new Windows.Foundation.Point()).X - 32) < 1;
            CompositionTarget.Rendering -= handler;
            await transition.Completion;
            double transitionCompleteMs = timer.Elapsed.TotalMilliseconds;
            results.Add(new { Iteration = i + 1, ShowCallMs = showCallMs, TransitionCompleteMs = transitionCompleteMs, NextRenderingCallbackMs = nextFrame.Task.IsCompletedSuccessfully ? nextFrame.Task.Result : (double?)null,
                GridRebuilds = renderRebuildCount - rebuilds, IconsCreated = iconCreateCount - icons, ImageDecodes = imageDecodeCount - decodes, WallpaperLookups = wallpaperLookupCount - lookups });
        }
        var checks = new Dictionary<string, bool>();
        foreach (var check in await VerifyQuickSettingsAsync()) checks[check.Key] = check.Value;
        checks["FooterKeepsLeftInsetAcrossReopens"] = footerInsetStable;
        string footerText = StatusText.Text;
        foreach (string text in new[] { "1 个应用", "9999 个应用", new string('长', 180) })
        {
            StatusText.Text = text; Root.UpdateLayout();
            var origin = StatusText.TransformToVisual(Root).TransformPoint(new Windows.Foundation.Point());
            footerInsetStable &= Math.Abs(origin.X - 32) < 1 && StatusText.ActualWidth <= 350.5;
        }
        StatusText.Text = footerText;
        checks["FooterKeepsInsetWhenStatusLengthChanges"] = footerInsetStable;
        foreach (var check in await VerifyDialogsAsync()) checks[check.Key] = check.Value;
        foreach (var check in await VerifySortingIntegrationAsync()) checks[check.Key] = check.Value;
        if (VM.Apps.FirstOrDefault() is { } menuApp)
        {
            var labels = BuildMenu(menuApp.Id).Items.OfType<Microsoft.UI.Xaml.Controls.MenuFlyoutItem>().Select(i => i.Text).ToArray();
            checks["PinAndDirectorySortMenusAvailable"] = labels.Any(t => t is "置顶" or "取消置顶") && labels.Any(t => t.Contains("当前目录"));
        }
        checks["NonFullscreenShellClassification"] = Native.GetProp(hwnd, "NonRudeHWND") == 1;
        await SaveUiSnapshotAsync("search-focused-0.3.0");
        int notificationQueryResult = Native.SHQueryUserNotificationState(out int notificationStateDuring);
        bool launcherForegroundDuringQuery = Native.GetForegroundWindow() == hwnd;
        checks["SearchBackgroundRetainsAlpha"] = SearchBox.Background is SolidColorBrush searchBackground && searchBackground.Color.A < 255;
        checks["SearchFocusBorderUniform"] = SearchBox.Resources["TextControlBorderThemeThicknessFocused"] is Microsoft.UI.Xaml.Thickness focusedThickness && focusedThickness.Top == focusedThickness.Bottom;
        if (VM.VisibleOrder.FirstOrDefault(id => VM.Folder(id) is not null) is { } testFolder)
        {
            OpenFolder(testFolder);
            await folderOpenCompletion.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var origin = FolderPanel.TransformToVisual(Root).TransformPoint(new Windows.Foundation.Point());
            checks["FolderRemainsCentered"] = Math.Abs(origin.X + FolderPanel.ActualWidth / 2 - Root.ActualWidth / 2) < 2 && Math.Abs(origin.Y + FolderPanel.ActualHeight / 2 - Root.ActualHeight / 2) < 2;
            string originalName = VM.Name(testFolder);
            await SaveUiSnapshotAsync("folder-display-0.3.0");
            checks["CloseButtonHiddenWhileBrowsing"] = FolderCloseButton.Visibility == Microsoft.UI.Xaml.Visibility.Collapsed;
            checks["ThreeFolderRowsFit"] = FolderScroll.ViewportHeight >= 3 * FolderRowHeight;
            checks["FolderButtonsNormallyTransparent"] = FolderCloseButton.Background is SolidColorBrush closeBrush && closeBrush.Color.A == 0;
            checks["FolderOverlayDoesNotDimBackground"] = FolderOverlay.Background is SolidColorBrush overlayBrush && overlayBrush.Color.A == 0;
            checks["AllFoldersAreSingleLevel"] = VM.State.Folders.All(f => f.ParentId is null && f.Children.All(id => VM.Folder(id) is null));
            int animationsBeforeNavigation = folderPopupAnimationCount;
            double panelHeightBeforeNavigation = FolderPanel.ActualHeight;
            string otherFolder = VM.State.Folders.FirstOrDefault(f => f.Id != testFolder && VM.IsVisible(f.Id))?.Id ?? testFolder;
            OpenFolder(otherFolder); await folderOpenCompletion.Task;
            OpenFolder(testFolder); await folderOpenCompletion.Task;
            FolderPanel.UpdateLayout();
            checks["NavigationKeepsPopupShell"] = folderPopupAnimationCount == animationsBeforeNavigation && Math.Abs(panelHeightBeforeNavigation - FolderPanel.ActualHeight) < 1;
            checks["FolderOpensWithDisplayTitle"] = !editingFolderTitle && FolderTitle.Visibility == Microsoft.UI.Xaml.Visibility.Collapsed;
            BeginFolderTitleEdit(); FolderTitle.Text = "临时编辑草稿"; RenderFolder();
            checks["CloseButtonVisibleWhileEditing"] = FolderCloseButton.Visibility == Microsoft.UI.Xaml.Visibility.Visible;
            checks["RefreshPreservesTitleDraft"] = FolderTitle.Text == "临时编辑草稿";
            await SaveUiSnapshotAsync("folder-edit-0.3.0");
            EndFolderTitleEdit(false);
            checks["CancelRestoresTitle"] = FolderTitleText.Text == originalName && VM.Name(testFolder) == originalName;
            BeginFolderTitleEdit(); FolderCloseButton.Focus(Microsoft.UI.Xaml.FocusState.Keyboard); await Task.Delay(50);
            checks["CloseButtonKeepsEditingWhenFocused"] = editingFolderTitle && FolderCloseButton.Visibility == Microsoft.UI.Xaml.Visibility.Visible;
            EndFolderTitleEdit(false);
            BeginFolderTitleEdit(); FolderTitle.Text = "   "; EndFolderTitleEdit(true);
            checks["BlankTitleRetainsOriginal"] = VM.Name(testFolder) == originalName;
            checks["TitleHasNoClearButton"] = FindPart<Microsoft.UI.Xaml.Controls.Button>(FolderTitle, "DeleteButton") is null;
            checks["FolderBackgroundUsesNeutralGlassOrAccessibleFallback"] = FolderPanel.Background is AcrylicBrush glass
                ? glass.TintColor.R == glass.TintColor.G && glass.TintColor.G == glass.TintColor.B && glass.TintOpacity < .2
                : FolderPanel.Background is SolidColorBrush;
            CloseFolder(); OpenFolder(testFolder); CloseFolder(); await folderCloseCompletion.Task.WaitAsync(TimeSpan.FromSeconds(5));
            checks["CanceledFolderOpenStaysClosed"] = FolderOverlay.Visibility == Microsoft.UI.Xaml.Visibility.Collapsed;
        }
        checks["SystemAcceptsBorderSuppression"] = Native.RemoveLauncherFrame(hwnd);
        checks["FullscreenPresenterActive"] = AppWindow.Presenter.Kind == Microsoft.UI.Windowing.AppWindowPresenterKind.FullScreen;
        long extendedStyle = Native.GetWindowLongPtr(hwnd, -20).ToInt64();
        checks["TaskbarAndSwitcherHidden"] = !AppWindow.IsShownInSwitchers && (extendedStyle & 0x80) != 0 && (extendedStyle & 0x40000) == 0;
        checks["NativeOpacitySupported"] = opacityAvailable;
        checks["BothWallpapersCached"] = SharpWallpaper.Source is not null && Wallpaper.Source is not null;
        HideLauncher(); await Task.Delay(55);
        ShowLauncher();
        await transition.Completion;
        checks["ReversalDoesNotHideNewOpening"] = transition.State == LauncherVisibility.Visible && Native.IsWindowVisible(hwnd);
        HideLauncher(); await Task.Delay(20); ShowLauncher(); await Task.Delay(20); HideLauncher(); await transition.Completion;
        checks["RapidToggleEndsHidden"] = transition.State == LauncherVisibility.Hidden && !Native.IsWindowVisible(hwnd);
        ShowLauncher(); await transition.Completion;
        var probe = new WindowTransition(DispatcherQueue, _ => { });
        _ = probe.MoveTo(true, true); await Task.Delay(70);
        _ = probe.MoveTo(false, true);
        checks["ReverseStartsAtCurrentProgress"] = probe.Progress > 0 && probe.Progress < 1;
        await probe.MoveTo(true, false);
        checks["ReducedMotionShowsImmediately"] = probe.Progress == 1 && probe.State == LauncherVisibility.Visible;
        await probe.MoveTo(false, false);
        checks["ReducedMotionHidesImmediately"] = probe.Progress == 0 && probe.State == LauncherVisibility.Hidden;
        checks["AltSpaceRegisters"] = shell.SetHotkey(1, 32);
        ApplyHotkey();
        var firstTile = AppGrid.Children.FirstOrDefault();
        Render();
        checks["UnchangedRenderRetainsControls"] = ReferenceEquals(firstTile, AppGrid.Children.FirstOrDefault());
        var tilePanels = tiles.Select(t => t.Content).OfType<Microsoft.UI.Xaml.Controls.StackPanel>().ToList();
        checks["UniformNameArea"] = tilePanels.All(p => p.Children.OfType<Microsoft.UI.Xaml.Controls.TextBlock>().First().Height == NameHeight);
        SearchBox.Text = "ncer-no-such-application-938591";
        await Task.Delay(100); // TextChanged is dispatched after the programmatic assignment.
        checks["SearchUpdatesResults"] = tiles.Count == 0;
        HideLauncher(); await transition.Completion; await Task.Delay(40);
        checks["HiddenWindowPreparesHome"] = SearchBox.Text == "" && page == 0 && tiles.Count > 0;
        firstTile = AppGrid.Children.FirstOrDefault();
        ShowLauncher();
        await transition.Completion;
        checks["ReopenAfterSearchRetainsPreparedHome"] = ReferenceEquals(firstTile, AppGrid.Children.FirstOrDefault());
        int previousRevision = visualRevision;
        await VM.RefreshAsync();
        checks["UnchangedCatalogDoesNotInvalidate"] = previousRevision == visualRevision;
        if (VM.Apps.FirstOrDefault() is { } app)
        {
            var bitmap = await GetIconAsync(app);
            checks["DecodedIconReused"] = bitmap is not null && ReferenceEquals(bitmap, await GetIconAsync(app));
        }
        int previousRebuilds = renderRebuildCount;
        columns = columns == 7 ? 6 : 7; Render();
        checks["GeometryChangeRebuilds"] = renderRebuildCount > previousRebuilds;
        columns = Math.Clamp((int)((Root.ActualWidth - 64) / 150), 3, 7); Render();
        HideLauncher(); await transition.Completion;
        var settingsProbe = new SettingsWindow(this);
        foreach (var check in await settingsProbe.VerifyContentAlignmentAsync()) checks[check.Key] = check.Value;
        var argument = Environment.GetCommandLineArgs().FirstOrDefault(a => a.StartsWith("--benchmark-output="));
        string output = argument is null ? Path.Combine(StateStore.DataDirectory, "reopen-benchmark.json") : argument["--benchmark-output=".Length..];
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
        HideLauncher(); await transition.Completion; await Task.Delay(100);
        Native.SHQueryUserNotificationState(out int notificationStateAfter);
        ShowLauncher(); await transition.Completion;
        await File.WriteAllTextAsync(output, JsonSerializer.Serialize(new { Note = "Warm reopen, 10 runs. Rendering callback is not a measurement of physical display latency. TransitionCompleteMs includes the animation. Notification state is system-wide and affected by the actual foreground application.", NotificationStateBefore = notificationStateBefore, NotificationStateDuring = notificationStateDuring, NotificationStateAfter = notificationStateAfter, LauncherForegroundDuringQuery = launcherForegroundDuringQuery, NotificationQueryResult = notificationQueryResult, ExtendedStyle = extendedStyle, IsShownInSwitchers = AppWindow.IsShownInSwitchers, Results = results, Checks = checks, TransitionTrace = transitionTrace }, new JsonSerializerOptions { WriteIndented = true }));
    }
}

