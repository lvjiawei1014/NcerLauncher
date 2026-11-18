using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;

namespace NcerLauncher;

public sealed partial class MainWindow
{
    private async Task<Dictionary<string, bool>> VerifyBackgroundAsync()
    {
        var checks = new Dictionary<string, bool>();
        bool original = VM.State.BlurWallpaper;
        string folder = VM.VisibleOrder.First(id => VM.Folder(id) is not null);
        try
        {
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
                SetBlurWallpaper(false); await Task.Delay(200); UpdateWallpaperMode(false);
                wallpaperBlend!.TryGetScalar("Mode", out float mode);
                checks["SharpModeHidesBlurredWallpaper"] = !VM.State.BlurWallpaper && mode == 0;
                ApplyTransitionFrame(.5); ApplyTransitionFrame(1);
                wallpaperBlend.TryGetScalar("Mode", out mode);
                checks["LauncherTransitionPreservesSharpMode"] = mode == 0;
                checks["WallpaperPreferenceDoesNotRebuildGrid"] = changes == 0 && ReferenceEquals(tile, AppGrid.Children.First());
            }
            finally { VM.Changed -= Changed; }
            await SaveUiSnapshotAsync("background-sharp");
            foreach (bool blur in new[] { false, true })
            {
                SetBlurWallpaper(blur); await Task.Delay(200);
                OpenFolder(folder); await folderOpenCompletion.Task.WaitAsync(TimeSpan.FromSeconds(5));
                if (BackgroundEffects)
                {
                    folderBlurBrush!.Properties.TryGetScalar("Blur.BlurAmount", out float amount);
                    checks[$"FolderBlurPersistsIn{(blur ? "Blur" : "Sharp")}Mode"] = amount == FolderBlurAmount && folderBlurVisual!.Opacity == 1;
                    checks["BackdropExcludesFolderAndDragLayers"] = Root.Children.IndexOf(FolderBackdrop) > Root.Children.IndexOf(Footer)
                        && Root.Children.IndexOf(FolderBackdrop) < Root.Children.IndexOf(FolderOverlay)
                        && Root.Children.IndexOf(FolderMotionLayer) > Root.Children.IndexOf(FolderBackdrop)
                        && Root.Children.IndexOf(DragLayer) > Root.Children.IndexOf(FolderBackdrop) && !FolderBackdrop.IsHitTestVisible;
                    checks["BackdropFillsWindow"] = folderBlurVisual!.RelativeSizeAdjustment.X == 1 && folderBlurVisual.RelativeSizeAdjustment.Y == 1;
                }
                await SaveUiSnapshotAsync(blur ? "folder-background-blurred" : "folder-background-sharp");
                SetBlurWallpaper(!blur); await Task.Delay(200);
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
        finally { interactionReducedMotion = false; ResetFolder(); SetBlurWallpaper(original); UpdateWallpaperMode(false); }
        return checks;
    }
}
