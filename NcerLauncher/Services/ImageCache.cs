using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using NcerLauncher.Core;

namespace NcerLauncher.Services;

public sealed record WallpaperFiles(string SharpPath, string BlurredPath);

public sealed class ImageCache
{
    private readonly SemaphoreSlim throttle = new(4);
    public async Task<string?> IconAsync(AppEntry app)
    {
        var directory = Path.Combine(StateStore.DataDirectory, "icons-v5");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, app.IconKey + ".png");
        if (File.Exists(path)) return path;
        await throttle.WaitAsync();
        try
        {
            if (File.Exists(path)) return path;
            return await Sta.Run(() =>
            {
                try { if (TryExtractIcon(app, path)) return path; }
                catch { /* Fall back to Shell for resource formats unsupported by native extraction. */ }
                var target = app.Kind == "Shell" && !Path.IsPathRooted(app.Target) ? "shell:AppsFolder\\" + app.Target : app.Target;
                var iid = typeof(IShellItemImageFactory).GUID;
                if (SHCreateItemFromParsingName(target, 0, ref iid, out var factory) != 0) return null;
                try
                {
                    if (factory.GetImage(new Size(128, 128), 0x104, out var bitmap) != 0) return null;
                    try { SaveBitmapWithAlpha(bitmap, path); return path; }
                    finally { DeleteObject(bitmap); }
                }
                finally { Marshal.ReleaseComObject(factory); }
            });
        }
        catch { return null; }
        finally { throttle.Release(); }
    }
    private static bool TryExtractIcon(AppEntry app, string destination)
    {
        if (app.Kind is "Shell" or AppEntry.ShellFolderKind) return false;
        string source = app.Location ?? app.Target;
        int index = 0;
        if (!string.IsNullOrWhiteSpace(app.IconLocation))
        {
            string location = app.IconLocation;
            int separator = location.LastIndexOf(',');
            if (separator >= 0 && int.TryParse(location[(separator + 1)..].Trim(), out var parsed))
            {
                // Shell links commonly expose ",0" when no custom icon is set.
                // Keep the executable as the source instead of requesting a framed Shell image.
                if (!string.IsNullOrWhiteSpace(location[..separator])) { source = location[..separator]; index = parsed; }
            }
            else source = location;
        }
        source = Environment.ExpandEnvironmentVariables(source.Trim().Trim('"'));
        if (!Path.IsPathFullyQualified(source) && Path.GetFileName(source) == source)
        {
            // Shell links often specify explorer.exe or shell32.dll by name.
            string? resolved = new[] { Path.GetDirectoryName(app.Target), Environment.SystemDirectory,
                Environment.GetFolderPath(Environment.SpecialFolder.Windows) }
                .Where(directory => !string.IsNullOrEmpty(directory))
                .Select(directory => Path.Combine(directory!, source)).FirstOrDefault(File.Exists);
            if (resolved is not null) source = resolved;
        }
        if (!File.Exists(source)) return false;
        nint[] handles = new nint[1]; uint[] ids = new uint[1];
        try
        {
            if (PrivateExtractIcons(source, index, 128, 128, handles, ids, 1, 0) != 1 || handles[0] == 0) return false;
            using var icon = Icon.FromHandle(handles[0]);
            using var bitmap = icon.ToBitmap();
            bitmap.Save(destination, ImageFormat.Png);
            return true;
        }
        finally { if (handles[0] != 0) Native.DestroyIcon(handles[0]); }
    }
    [DllImport("user32.dll", EntryPoint = "PrivateExtractIconsW", CharSet = CharSet.Unicode)]
    private static extern uint PrivateExtractIcons(string file, int index, int width, int height, [Out] nint[] icons, [Out] uint[] ids, uint count, uint flags);
    public Task<WallpaperFiles?> WallpaperAsync(int x, int y) => Sta.Run<WallpaperFiles?>(() =>
    {
        try
        {
            string source = "";
            var wallpaper = (IDesktopWallpaper)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("C2CF3110-460E-4FC1-B9D0-8A1C0C9CC4BD"))!)!;
            try
            {
                wallpaper.GetMonitorDevicePathCount(out var count);
                for (uint i = 0; i < count; i++)
                {
                    wallpaper.GetMonitorDevicePathAt(i, out var monitor);
                    wallpaper.GetMonitorRECT(monitor, out var rect);
                    if (x >= rect.Left && x < rect.Right && y >= rect.Top && y < rect.Bottom) { wallpaper.GetWallpaper(monitor, out source); break; }
                }
            }
            finally { Marshal.ReleaseComObject(wallpaper); }
            if (!File.Exists(source)) source = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "Windows", "Themes", "TranscodedWallpaper");
            if (!File.Exists(source)) return null;
            var destination = Path.Combine(StateStore.DataDirectory, "background-" + AppIdentity.Hash(source + File.GetLastWriteTimeUtc(source)) + ".jpg");
            if (File.Exists(destination)) return new WallpaperFiles(source, destination);
            using var input = Image.FromFile(source);
            // Two-pass resampling deliberately discards high-frequency detail; the cached result is static.
            int width = 72, height = Math.Max(24, input.Height * width / input.Width);
            using var small = new Bitmap(width, height);
            using (var g = Graphics.FromImage(small)) { g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.DrawImage(input, 0, 0, width, height); }
            using var output = new Bitmap(1600, Math.Max(600, input.Height * 1600 / input.Width));
            using (var g = Graphics.FromImage(output)) { g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.DrawImage(small, 0, 0, output.Width, output.Height); }
            output.Save(destination, ImageFormat.Jpeg);
            return new WallpaperFiles(source, destination);
        }
        catch { return null; }
    });
    [ComImport, Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory { [PreserveSig] int GetImage(Size size, uint flags, out nint bitmap); }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SHCreateItemFromParsingName(string path, nint context, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory item);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint obj);
    [StructLayout(LayoutKind.Sequential)] private struct BITMAP { public int Type, Width, Height, WidthBytes; public ushort Planes, BitsPixel; public nint Bits; }
    [StructLayout(LayoutKind.Sequential)] private struct BITMAPINFO { public uint Size; public int Width, Height; public ushort Planes, BitCount; public uint Compression, SizeImage; public int XPels, YPels; public uint ClrUsed, ClrImportant; }
    [DllImport("gdi32.dll")] private static extern int GetObject(nint obj, int size, out BITMAP bitmap);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(nint dc, nint bitmap, uint start, uint lines, nint bits, ref BITMAPINFO info, uint usage);
    [DllImport("user32.dll")] private static extern nint GetDC(nint hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint hwnd, nint dc);
    private static void SaveBitmapWithAlpha(nint handle, string path)
    {
        GetObject(handle, Marshal.SizeOf<BITMAP>(), out var native);
        using var bitmap = new Bitmap(native.Width, native.Height, PixelFormat.Format32bppPArgb);
        var pixels = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        var dc = GetDC(0);
        try
        {
            var info = new BITMAPINFO { Size = (uint)Marshal.SizeOf<BITMAPINFO>(), Width = native.Width, Height = -native.Height, Planes = 1, BitCount = 32 };
            if (GetDIBits(dc, handle, 0, (uint)native.Height, pixels.Scan0, ref info, 0) == 0) throw new IOException("无法解码应用图标");
            var bytes = new byte[pixels.Stride * bitmap.Height]; Marshal.Copy(pixels.Scan0, bytes, 0, bytes.Length);
            bool hasAlpha = false; for (int i = 3; i < bytes.Length; i += 4) if (bytes[i] != 0) { hasAlpha = true; break; }
            if (!hasAlpha) { for (int i = 3; i < bytes.Length; i += 4) bytes[i] = 255; Marshal.Copy(bytes, 0, pixels.Scan0, bytes.Length); }
        }
        finally { ReleaseDC(0, dc); bitmap.UnlockBits(pixels); }
        bitmap.Save(path, ImageFormat.Png);
    }
    [ComImport, Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDesktopWallpaper
    {
        void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitor, [MarshalAs(UnmanagedType.LPWStr)] string wallpaper);
        void GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitor, [MarshalAs(UnmanagedType.LPWStr)] out string wallpaper);
        void GetMonitorDevicePathAt(uint index, [MarshalAs(UnmanagedType.LPWStr)] out string monitor);
        void GetMonitorDevicePathCount(out uint count);
        void GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string monitor, out Native.RECT rect);
    }
}


