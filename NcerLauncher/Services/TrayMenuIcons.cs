using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace NcerLauncher.Services;

public sealed partial class ShellIntegration
{
    partial void AddTrayMenuIcons(nint menu, List<nint> icons)
    {
        int size = Math.Max(16, (int)Math.Round(16 * Native.GetDpiForWindow(hwnd) / 96.0));
        using var font = new Font("Segoe Fluent Icons", size, GraphicsUnit.Pixel);
        using var brush = new SolidBrush(SystemColors.MenuText);
        using var format = new StringFormat(StringFormat.GenericTypographic)
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
            FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip
        };
        (uint command, string glyph)[] commands = [
            (1, "\uE8A9"), // ViewAll
            (2, "\uE713"), // Settings
            (3, "\uE72C"), // Refresh
            (4, "\uE8BB")  // Close
        ];
        foreach (var (command, glyph) in commands)
        {
            var header = new BitmapInfoHeader
            {
                Size = (uint)Marshal.SizeOf<BitmapInfoHeader>(),
                Width = size,
                Height = -size,
                Planes = 1,
                BitCount = 32
            };
            nint handle = CreateDIBSection(0, ref header, 0, out nint pixels, 0, 0);
            if (handle == 0) continue;
            icons.Add(handle);
            using (var bitmap = new Bitmap(size, size, size * 4, PixelFormat.Format32bppPArgb, pixels))
            using (var graphics = Graphics.FromImage(bitmap))
            {
                graphics.Clear(Color.Transparent);
                graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                graphics.DrawString(glyph, font, brush, new RectangleF(0, 0, size, size), format);
            }
            var item = new MenuItemInfo
            {
                Size = (uint)Marshal.SizeOf<MenuItemInfo>(),
                Mask = 0x80, // MIIM_BITMAP
                Bitmap = handle
            };
            SetMenuItemInfoW(menu, command, false, ref item);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint Size;
        public int Width, Height;
        public ushort Planes, BitCount;
        public uint Compression, ImageSize;
        public int XPixelsPerMeter, YPixelsPerMeter;
        public uint ColorsUsed, ColorsImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MenuItemInfo
    {
        public uint Size, Mask, Type, State, Id;
        public nint Submenu, CheckedBitmap, UncheckedBitmap, ItemData, Text;
        public uint TextLength;
        public nint Bitmap;
    }

    [DllImport("gdi32.dll")]
    private static extern nint CreateDIBSection(nint dc, ref BitmapInfoHeader header, uint usage,
        out nint pixels, nint section, uint offset);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetMenuItemInfoW(nint menu, uint item, [MarshalAs(UnmanagedType.Bool)] bool byPosition,
        ref MenuItemInfo info);
}
