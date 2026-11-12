using Microsoft.UI.Xaml.Media.Imaging;
using NcerLauncher.Core;
using NcerLauncher.Services;
using Windows.Storage;

namespace NcerLauncher;

public sealed partial class MainWindow
{
    private int visualRevision;
    private (int Revision, int Page, string Query, int Columns, int Rows, double Width, double Height)? renderKey;
    // UI-thread owned. Share both completed images and pending loads between folder previews and tiles.
    private readonly Dictionary<string, Task<BitmapImage?>> iconImages = [];
    private readonly Queue<string> iconOrder = new();
    private Task<BitmapImage?> GetIconAsync(AppEntry app)
    {
        if (iconImages.TryGetValue(app.IconKey, out var existing)) return existing;
        while (iconOrder.Count >= 512) iconImages.Remove(iconOrder.Dequeue());
        var completion = new TaskCompletionSource<BitmapImage?>();
        iconImages[app.IconKey] = completion.Task;
        iconOrder.Enqueue(app.IconKey);
        _ = LoadAsync();
        return completion.Task;

        async Task LoadAsync()
        {
            BitmapImage? bitmap = null;
            try
            {
                var path = await VM.Images.IconAsync(app);
                if (path is not null)
                {
                    var file = await StorageFile.GetFileFromPathAsync(path);
                    using var stream = await file.OpenReadAsync();
                    bitmap = new BitmapImage { DecodePixelWidth = 128 };
                    imageDecodeCount++;
                    await bitmap.SetSourceAsync(stream);
                }
            }
            catch { bitmap = null; }
            // Failed loads can be retried on the next refresh rather than cached forever.
            if (bitmap is null && iconImages.GetValueOrDefault(app.IconKey) == completion.Task) iconImages.Remove(app.IconKey);
            completion.TrySetResult(bitmap);
        }
    }

    private nint wallpaperMonitor;
    private DateTime wallpaperChecked;
    private int wallpaperRequest;
    private bool wallpaperLoading;
    private string? wallpaperPath;
    private async void RefreshWallpaper(bool invalidate = false)
    {
        Native.GetCursorPos(out var point);
        var monitor = Native.MonitorFromPoint(point, 2);
        if (!invalidate && monitor == wallpaperMonitor && (wallpaperLoading || DateTime.UtcNow - wallpaperChecked < TimeSpan.FromMinutes(2))) return;
        wallpaperMonitor = monitor;
        wallpaperLoading = true;
        int request = ++wallpaperRequest;
        try
        {
            wallpaperLookupCount++;
            var paths = await VM.Images.WallpaperAsync(point.X, point.Y);
            if (request != wallpaperRequest) return;
            if (paths is not null && paths.BlurredPath != wallpaperPath)
            {
                async Task<BitmapImage> Decode(string path)
                {
                    var file = await StorageFile.GetFileFromPathAsync(path);
                    using var stream = await file.OpenReadAsync();
                    var bitmap = new BitmapImage { DecodePixelWidth = 1600 };
                    await bitmap.SetSourceAsync(stream);
                    return bitmap;
                }
                var images = await Task.WhenAll(Decode(paths.SharpPath), Decode(paths.BlurredPath));
                while (transition.State is LauncherVisibility.Opening or LauncherVisibility.Closing) await transition.Completion;
                if (request != wallpaperRequest) return;
                SharpWallpaper.Source = images[0]; Wallpaper.Source = images[1];
                wallpaperPath = paths.BlurredPath;
                ApplyTransitionFrame(transition.Progress);
                if (transition.State == LauncherVisibility.Visible && TransitionEffects)
                {
                    var visual = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(Wallpaper);
                    var fade = visual.Compositor.CreateScalarKeyFrameAnimation();
                    fade.InsertKeyFrame(0, 0); fade.InsertKeyFrame(1, 1);
                    fade.Duration = TimeSpan.FromMilliseconds(120); visual.StartAnimation("Opacity", fade);
                }
            }
            wallpaperChecked = DateTime.UtcNow;
        }
        catch { /* Keep the previous background if a wallpaper file disappears during loading. */ }
        finally { if (request == wallpaperRequest) wallpaperLoading = false; }
    }
}
