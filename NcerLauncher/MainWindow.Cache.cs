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
    private int wallpaperDecodeWidth, wallpaperDecodeHeight;
    private async void RefreshWallpaper(bool invalidate = false)
    {
        if (VM.State.HideWallpaper) return;
        Native.GetCursorPos(out var point);
        var monitor = Native.IsWindowVisible(hwnd) ? Native.MonitorFromWindow(hwnd, 2)
            : primaryMonitor ? Native.MonitorFromPoint(default, 1) : Native.MonitorFromPoint(point, 2);
        var info = new Native.MONITORINFO { Size = (uint)System.Runtime.InteropServices.Marshal.SizeOf<Native.MONITORINFO>() };
        if (Native.GetMonitorInfo(monitor, ref info))
        {
            var bounds = info.Monitor;
            point.X = bounds.Left + (bounds.Right - bounds.Left) / 2;
            point.Y = bounds.Top + (bounds.Bottom - bounds.Top) / 2;
        }
        if (!invalidate && monitor == wallpaperMonitor && (wallpaperLoading || DateTime.UtcNow - wallpaperChecked < TimeSpan.FromMinutes(2))) return;
        wallpaperMonitor = monitor;
        wallpaperLoading = true;
        int request = ++wallpaperRequest;
        try
        {
            wallpaperLookupCount++;
            var paths = await VM.Images.WallpaperAsync(point.X, point.Y);
            if (request != wallpaperRequest) return;
            int desiredWidth = Math.Max(1, AppWindow.Size.Width), desiredHeight = Math.Max(1, AppWindow.Size.Height);
            if (paths is not null && (paths.BlurredPath != wallpaperPath || desiredWidth != wallpaperDecodeWidth || desiredHeight != wallpaperDecodeHeight))
            {
                async Task<BitmapImage> Decode(string path, bool sharp)
                {
                    var file = await StorageFile.GetFileFromPathAsync(path);
                    using var stream = await file.OpenReadAsync();
                    int decodeWidth = 1600;
                    if (sharp)
                    {
                        var decoder = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(stream);
                        double scale = Math.Min(1, Math.Max((double)desiredWidth / decoder.PixelWidth, (double)desiredHeight / decoder.PixelHeight));
                        decodeWidth = Math.Max(1, (int)Math.Ceiling(decoder.PixelWidth * scale));
                        stream.Seek(0);
                    }
                    var bitmap = new BitmapImage { DecodePixelWidth = decodeWidth };
                    await bitmap.SetSourceAsync(stream);
                    return bitmap;
                }
                var images = await Task.WhenAll(Decode(paths.SharpPath, true), Decode(paths.BlurredPath, false));
                while (transition.State is LauncherVisibility.Opening or LauncherVisibility.Closing) await transition.Completion;
                if (request != wallpaperRequest) return;
                SharpWallpaper.Source = images[0]; Wallpaper.Source = images[1];
                wallpaperPath = paths.BlurredPath; wallpaperDecodeWidth = desiredWidth; wallpaperDecodeHeight = desiredHeight;
                ApplyTransitionFrame(transition.Progress);
            }
            wallpaperChecked = DateTime.UtcNow;
        }
        catch { /* Keep the previous background if a wallpaper file disappears during loading. */ }
        finally { if (request == wallpaperRequest) wallpaperLoading = false; }
    }
}
