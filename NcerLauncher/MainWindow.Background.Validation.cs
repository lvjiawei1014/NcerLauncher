using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using NcerLauncher.Core;
using NcerLauncher.Services;

namespace NcerLauncher;

public sealed partial class MainWindow
{
    private async Task<Dictionary<string, bool>> VerifyBackgroundAsync()
    {
        var checks = new Dictionary<string, bool>();
        var original = VM.State.BackgroundMode;
        string folder = VM.VisibleOrder.First(id => VM.Folder(id) is not null);
        try
        {
            SetBackgroundMode(BackgroundMode.BlurredWallpaper);
            RefreshWallpaper(true);
            var deadline = DateTime.UtcNow.AddSeconds(8);
            while (wallpaperLoading && DateTime.UtcNow < deadline) await Task.Delay(40);
            checks["BothWallpaperSourcesAvailable"] = SharpWallpaper.Source is not null && Wallpaper.Source is not null;
            checks["SharpDecodeMatchesDisplay"] = SharpWallpaper.Source is Microsoft.UI.Xaml.Media.Imaging.BitmapImage bitmap && bitmap.DecodePixelWidth > 0 && wallpaperDecodeWidth == Math.Max(1, AppWindow.Size.Width);
            var tile = AppGrid.Children.First();
            int changes = 0; void Changed() => changes++;
            VM.Changed += Changed;
            try
            {
                SetBackgroundMode(BackgroundMode.SharpWallpaper); await Task.Delay(200); UpdateWallpaperMode(false);
                wallpaperBlend!.TryGetScalar("Mode", out float mode);
                checks["SharpModeHidesBlurredWallpaper"] = VM.State.BackgroundMode == BackgroundMode.SharpWallpaper && mode == 0;
                ApplyTransitionFrame(.5); ApplyTransitionFrame(1);
                wallpaperBlend.TryGetScalar("Mode", out mode);
                checks["LauncherTransitionPreservesSharpMode"] = mode == 0;
                checks["WallpaperPreferenceDoesNotRebuildGrid"] = changes == 0 && ReferenceEquals(tile, AppGrid.Children.First());
            }
            finally { VM.Changed -= Changed; }
            await SaveUiSnapshotAsync("background-sharp");
            RefreshWallpaper(true);
            var startingRequest = wallpaperRequest;
            SetBackgroundMode(BackgroundMode.Translucent);
            var translucentRequest = wallpaperRequest;
            var translucentLookups = wallpaperLookupCount;
            RefreshWallpaper(true);
            await Task.Delay(200);
            checks["TranslucencyHidesBothWallpaperLayers"] = Wallpaper.Visibility == Visibility.Collapsed && SharpWallpaper.Visibility == Visibility.Collapsed;
            checks["TranslucencySkipsWallpaperLookups"] = translucentRequest != startingRequest && wallpaperRequest == translucentRequest
                && !wallpaperLoading && wallpaperLookupCount == translucentLookups;
            checks["TranslucencyUsesUnblurredBackdrop"] = !BackgroundEffects || SystemBackdrop is UnblurredBackdrop
                && Root.Background is SolidColorBrush { Color.A: 0 }
                && Tint.Background is SolidColorBrush translucentTint && translucentTint.Color.A is > 0 and < 255;
            ApplyBackgroundAppearance(light: true, opaque: true);
            checks["TranslucencyFallbackIsOpaqueWithoutWallpaper"] = SystemBackdrop is null && Wallpaper.Visibility == Visibility.Collapsed
                && SharpWallpaper.Visibility == Visibility.Collapsed && Tint.Background is SolidColorBrush { Color.A: 255 }
                && VM.State.BackgroundMode == BackgroundMode.Translucent;
            ApplyAppearance();
            checks["TranslucencyDoesNotRebuildGrid"] = ReferenceEquals(tile, AppGrid.Children.First());
            var rootVisual = ElementCompositionPreview.GetElementVisual(Root);
            bool usesFade = AnimateLauncherTransition;
            var tintBrush = Tint.Background;
            HideLauncher();
            checks["TranslucentLauncherStartsClosingWithEffects"] = transition.State == (usesFade ? LauncherVisibility.Closing : LauncherVisibility.Hidden);
            await transition.Completion.WaitAsync(TimeSpan.FromSeconds(3));
            checks["TranslucentLauncherHidesAfterFade"] = transition.State == LauncherVisibility.Hidden && !Native.IsWindowVisible(hwnd);
            ShowLauncher();
            checks["TranslucentLauncherStartsOpeningWithEffects"] = transition.State == (usesFade ? LauncherVisibility.Opening : LauncherVisibility.Visible)
                && Native.IsWindowVisible(hwnd);
            if (usesFade)
            {
                ApplyTransitionFrame(.5);
                checks["TranslucencyFadeChangesSceneOpacityWithoutLayeredStyle"] = rootVisual.Opacity == .5f
                    && (Native.GetWindowLongPtr(hwnd, -20).ToInt64() & 0x80000L) == 0;
            }
            await transition.Completion.WaitAsync(TimeSpan.FromSeconds(3));
            checks["TranslucentFadeCompletesWithFullForegroundOpacity"] = transition.State == LauncherVisibility.Visible && rootVisual.Opacity == 1
                && (tintBrush as SolidColorBrush)?.Color.A == (Tint.Background as SolidColorBrush)?.Color.A;
            OpenFolder(folder); await folderOpenCompletion.Task.WaitAsync(TimeSpan.FromSeconds(5));
            checks["FolderBlurWorksWithTranslucency"] = !BackgroundEffects || folderBlurVisual?.Opacity == 1;
            checks["FolderBlurSamplesOnlyLauncherControlsInTranslucentMode"] = SystemBackdrop is not UnblurredBackdrop
                || folderBlurSource is CompositionSurfaceBrush && folderContentSurface?.SourceVisual == ElementCompositionPreview.GetElementVisual(LauncherContent)
                    && folderContentVisual?.Opacity == 0 && !LauncherContent.Children.Contains(Tint);
            await SaveUiSnapshotAsync("folder-background-translucent");
            SetBackgroundMode(BackgroundMode.SharpWallpaper);
            checks["OpenFolderSwitchesToWallpaperBackdrop"] = !BackgroundEffects
                || folderBlurSource is CompositionBackdropBrush && folderBlurVisual?.Opacity == 1
                    && ElementCompositionPreview.GetElementVisual(LauncherContent).Opacity == 1;
            SetBackgroundMode(BackgroundMode.Translucent);
            checks["OpenFolderRestoresTranslucentBackdrop"] = SystemBackdrop is not UnblurredBackdrop
                || folderBlurSource is CompositionSurfaceBrush && folderBlurVisual?.Opacity == 1;
            CloseFolder(); await folderCloseCompletion.Task.WaitAsync(TimeSpan.FromSeconds(5));
            checks["ClosingFolderRestoresLauncherContent"] = ElementCompositionPreview.GetElementVisual(LauncherContent).Opacity == 1;
            SetBackgroundMode(BackgroundMode.SharpWallpaper);
            checks["WallpaperModeDetachesTranslucencyAndRefreshes"] = SystemBackdrop is null && wallpaperLookupCount > translucentLookups;
            SetBackgroundMode(BackgroundMode.Translucent);
            SetBackgroundMode(BackgroundMode.BlurredWallpaper);
            SetBackgroundMode(BackgroundMode.Translucent);
            await Task.Delay(200);
            checks["RapidBackgroundSwitchesKeepWallpaperHidden"] = VM.State.BackgroundMode == BackgroundMode.Translucent
                && Wallpaper.Visibility == Visibility.Collapsed && SharpWallpaper.Visibility == Visibility.Collapsed && !wallpaperLoading;
            foreach (bool blur in new[] { false, true })
            {
                SetBackgroundMode(blur ? BackgroundMode.BlurredWallpaper : BackgroundMode.SharpWallpaper); await Task.Delay(200);
                OpenFolder(folder); await folderOpenCompletion.Task.WaitAsync(TimeSpan.FromSeconds(5));
                if (BackgroundEffects)
                {
                    folderBlurBrush!.Properties.TryGetScalar("Blur.BlurAmount", out float amount);
                    checks[$"FolderBlurPersistsIn{(blur ? "Blur" : "Sharp")}Mode"] = amount == FolderBlurAmount && folderBlurVisual!.Opacity == 1;
                    checks["BackdropExcludesFolderAndDragLayers"] = Root.Children.IndexOf(FolderBackdrop) > Root.Children.IndexOf(LauncherContent)
                        && LauncherContent.Children.Contains(Footer)
                        && Root.Children.IndexOf(FolderBackdrop) < Root.Children.IndexOf(FolderOverlay)
                        && Root.Children.IndexOf(FolderMotionLayer) > Root.Children.IndexOf(FolderBackdrop)
                        && Root.Children.IndexOf(DragLayer) > Root.Children.IndexOf(FolderBackdrop) && !FolderBackdrop.IsHitTestVisible;
                    checks["BackdropFillsWindow"] = folderBlurVisual!.RelativeSizeAdjustment.X == 1 && folderBlurVisual.RelativeSizeAdjustment.Y == 1;
                }
                await SaveUiSnapshotAsync(blur ? "folder-background-blurred" : "folder-background-sharp");
                SetBackgroundMode(blur ? BackgroundMode.SharpWallpaper : BackgroundMode.BlurredWallpaper); await Task.Delay(200);
                checks["ModeSwitchKeepsOpenFolderBlurred"] = !BackgroundEffects || folderBlurVisual?.Opacity == 1;
                CloseFolder(); await folderCloseCompletion.Task.WaitAsync(TimeSpan.FromSeconds(5));
                checks["ClosingRemovesBackdropEffect"] = folderBlurVisual is null || folderBlurVisual.Opacity == 0;
                UpdateWallpaperMode(false); wallpaperBlend!.TryGetScalar("Mode", out float restored);
                checks["ClosingRestoresSelectedWallpaperMode"] = restored == (!blur ? 1 : 0);
            }
            OpenFolder(folder); await Task.Delay(45); CloseFolder(); await Task.Delay(45); OpenFolder(folder);
            await folderOpenCompletion.Task.WaitAsync(TimeSpan.FromSeconds(5));
            checks["BackdropSurvivesReversal"] = !BackgroundEffects || folderBlurVisual?.Opacity == 1;
            FinishFolderForResize();
            checks["BackdropHostMatchesRootBounds"] = Math.Abs(FolderBackdrop.ActualWidth - Root.ActualWidth) < 1 && Math.Abs(FolderBackdrop.ActualHeight - Root.ActualHeight) < 1;
            ResetFolder(); checks["ResetClearsBackdrop"] = folderBlurVisual is null || folderBlurVisual.Opacity == 0;
            interactionReducedMotion = true; OpenFolder(folder);
            checks["ReducedMotionSetsBackdropImmediately"] = folderPhase == FolderPhase.Open && (!BackgroundEffects || folderBlurVisual?.Opacity == 1);
            CloseFolder(); checks["ReducedMotionClearsBackdropImmediately"] = folderBlurVisual is null || folderBlurVisual.Opacity == 0;
            interactionReducedMotion = false;
            DisposeFolderBackdrop();
            checks["BackdropResourcesReleased"] = ElementCompositionPreview.GetElementChildVisual(FolderBackdrop) is null && folderBlurBrush is null;
            OpenFolder(folder); await folderOpenCompletion.Task.WaitAsync(TimeSpan.FromSeconds(5));
            checks["BackdropCanReinitialize"] = !BackgroundEffects || folderBlurBrush is not null;
        }
        finally { interactionReducedMotion = false; ResetFolder(); SetBackgroundMode(original); UpdateWallpaperMode(false); }
        return checks;
    }
}
