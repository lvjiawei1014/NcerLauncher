using System.Runtime.InteropServices;

namespace NcerLauncher.Services;

internal static class Native
{
    [DllImport("user32.dll", EntryPoint = "MessageBoxW", CharSet = CharSet.Unicode)]
    internal static extern int MessageBox(nint window, string text, string caption, uint type);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool SetProp(nint hwnd, string name, nint value);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern nint GetProp(nint hwnd, string name);
    [DllImport("shell32.dll")] internal static extern int SHQueryUserNotificationState(out int state);
    private static bool classificationFailureLogged;
    internal static void SuppressFullscreenClassification(nint hwnd)
    {
        if (GetProp(hwnd, "NonRudeHWND") == 1) return;
        if (!SetProp(hwnd, "NonRudeHWND", 1) && !classificationFailureLogged)
        {
            classificationFailureLogged = true;
            string message = $"{DateTimeOffset.Now:O} NonRudeHWND failed: {Marshal.GetLastWin32Error()}";
            System.Diagnostics.Trace.TraceError(message);
            try { File.AppendAllText(Path.Combine(NcerLauncher.Core.StateStore.DataDirectory, "window-diagnostics.log"), message + Environment.NewLine); } catch { }
        }
    }
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] internal static extern nint GetWindowLongPtr(nint hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)] private static extern nint SetWindowLongPtr(nint hwnd, int index, nint value);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetLayeredWindowAttributes(nint hwnd, uint color, byte alpha, uint flags);
    private const long LayeredWindowStyle = 0x80000;
    internal static void HideFromTaskbar(nint hwnd)
    {
        long style = GetWindowLongPtr(hwnd, -20).ToInt64();
        SetWindowLongPtr(hwnd, -20, (nint)((style | 0x80L) & ~0x40000L));
    }
    internal static bool SetWindowOpacity(nint hwnd, double opacity)
    {
        long style = GetWindowLongPtr(hwnd, -20).ToInt64();
        if ((style & LayeredWindowStyle) == 0) SetWindowLongPtr(hwnd, -20, (nint)(style | LayeredWindowStyle));
        if (SetLayeredWindowAttributes(hwnd, 0, (byte)Math.Clamp(Math.Round(opacity * 255), 0, 255), 2)) return true;
        // Removing the layered style restores an ordinary fully opaque window on failure.
        ClearWindowOpacity(hwnd);
        return false;
    }
    internal static void ClearWindowOpacity(nint hwnd)
    {
        long style = GetWindowLongPtr(hwnd, -20).ToInt64();
        if ((style & LayeredWindowStyle) != 0)
            SetWindowLongPtr(hwnd, -20, (nint)(style & ~LayeredWindowStyle));
    }
    internal const uint DwmBorderColor = 34, DwmCornerPreference = 33;
    internal const uint DwmColorNone = 0xfffffffe, DwmDoNotRound = 1;
    [DllImport("dwmapi.dll")] internal static extern int DwmSetWindowAttribute(nint hwnd, uint attribute, in uint value, uint size);
    [StructLayout(LayoutKind.Sequential)] private struct DwmBlurBehind { public uint Flags; public int Enabled; public nint Region; public int TransitionOnMaximized; }
    [DllImport("dwmapi.dll")] private static extern int DwmEnableBlurBehindWindow(nint hwnd, in DwmBlurBehind options);
    [DllImport("gdi32.dll")] private static extern nint CreateRectRgn(int left, int top, int right, int bottom);
    [DllImport("gdi32.dll")] internal static extern int DeleteObject(nint handle);
    [DllImport("gdi32.dll")] private static extern nint GetStockObject(int index);
    [DllImport("user32.dll")] private static extern int FillRect(nint dc, in RECT rect, nint brush);
    [DllImport("user32.dll")] internal static extern int GetClientRect(nint hwnd, out RECT rect);
    [DllImport("user32.dll")] private static extern nint GetDC(nint hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint hwnd, nint dc);

    internal static bool SetPerPixelTransparency(nint hwnd, bool enabled)
    {
        // On modern Windows this enables alpha compositing. The empty region excludes the client from legacy blur.
        nint region = enabled ? CreateRectRgn(0, 0, 0, 0) : 0;
        if (enabled && region == 0) return false;
        try
        {
            var options = new DwmBlurBehind { Flags = enabled ? 3u : 1u, Enabled = enabled ? 1 : 0, Region = region };
            return DwmEnableBlurBehindWindow(hwnd, in options) >= 0;
        }
        finally { if (region != 0) DeleteObject(region); }
    }

    internal static bool ClearClientAlpha(nint hwnd, nint dc)
        => GetClientRect(hwnd, out var rect) != 0 && FillRect(dc, in rect, GetStockObject(4)) != 0;

    internal static void ClearClientAlpha(nint hwnd)
    {
        nint dc = GetDC(hwnd);
        if (dc == 0) return;
        try { ClearClientAlpha(hwnd, dc); }
        finally { ReleaseDC(hwnd, dc); }
    }
    internal static bool RemoveLauncherFrame(nint hwnd, bool rounded = false)
    {
        // The presenter can leave WS_BORDER/non-client pixels behind on a
        // transparent window. Remove those before applying our single clip.
        long style = GetWindowLongPtr(hwnd, -16).ToInt64();
        long cleanStyle = style & ~0x00c40000L; // WS_CAPTION | WS_THICKFRAME
        long extended = GetWindowLongPtr(hwnd, -20).ToInt64();
        long cleanExtended = extended & ~0x00020301L; // edge/modal-frame styles
        if (style != cleanStyle || extended != cleanExtended)
        {
            SetWindowLongPtr(hwnd, -16, (nint)cleanStyle);
            SetWindowLongPtr(hwnd, -20, (nint)cleanExtended);
            SetWindowPos(hwnd, 0, 0, 0, 0, 0, 0x37); // FRAMECHANGED, no move/size/activation/z-order
        }
        uint border = DwmColorNone, corners = DwmDoNotRound;
        if (rounded)
        {
            GetWindowRect(hwnd, out var rect);
            int radius = (int)(12 * GetDpiForWindow(hwnd) / 96.0);
            nint region = CreateRoundRectRgn(0, 0, rect.Right - rect.Left, rect.Bottom - rect.Top, radius * 2, radius * 2);
            if (SetWindowRgn(hwnd, region, true) == 0) DeleteObject(region);
        }
        else SetWindowRgn(hwnd, 0, true);
        int borderResult = DwmSetWindowAttribute(hwnd, DwmBorderColor, in border, sizeof(uint));
        int cornerResult = DwmSetWindowAttribute(hwnd, DwmCornerPreference, in corners, sizeof(uint));
        return borderResult == 0 && cornerResult == 0;
    }
    [DllImport("user32.dll")] internal static extern bool GetWindowRect(nint hwnd, out RECT rect);
    [DllImport("gdi32.dll")] private static extern nint CreateRoundRectRgn(int left, int top, int right, int bottom, int width, int height);
    [DllImport("user32.dll")] private static extern int SetWindowRgn(nint hwnd, nint region, bool redraw);
    [StructLayout(LayoutKind.Sequential)] internal struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] internal struct STYLESTRUCT { public uint OldStyle, NewStyle; }
    [StructLayout(LayoutKind.Sequential)] internal struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] internal struct MONITORINFO { public uint Size; public RECT Monitor, Work; public uint Flags; }
    [DllImport("user32.dll")] internal static extern bool GetCursorPos(out POINT point);
    [DllImport("user32.dll")] internal static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32.dll")] internal static extern nint MonitorFromPoint(POINT pt, uint flags);
    [DllImport("user32.dll")] internal static extern nint MonitorFromWindow(nint hwnd, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern bool GetMonitorInfo(nint monitor, ref MONITORINFO info);
    [DllImport("user32.dll")] internal static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")] internal static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] internal static extern bool ShowWindow(nint hwnd, int command);
    [DllImport("user32.dll")] internal static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] internal static extern bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] internal static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] internal static extern bool UnregisterHotKey(nint hwnd, int id);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern uint RegisterWindowMessage(string message);
    [DllImport("user32.dll")] internal static extern bool PostMessage(nint hwnd, uint message, nint w, nint l);
    internal delegate nint SubclassProc(nint hwnd, uint msg, nint wp, nint lp, nuint id, nuint data);
    [DllImport("comctl32.dll")] internal static extern bool SetWindowSubclass(nint hwnd, SubclassProc callback, nuint id, nuint data);
    [DllImport("comctl32.dll")] internal static extern bool RemoveWindowSubclass(nint hwnd, SubclassProc callback, nuint id);
    [DllImport("comctl32.dll")] internal static extern nint DefSubclassProc(nint hwnd, uint message, nint w, nint l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern nint LoadImage(nint instance, string name, uint type, int x, int y, uint flags);
    [DllImport("user32.dll")] internal static extern bool DestroyIcon(nint icon);
    [DllImport("user32.dll")] internal static extern nint CreatePopupMenu();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern bool AppendMenu(nint menu, uint flags, nuint id, string text);
    [DllImport("user32.dll")] internal static extern int TrackPopupMenu(nint menu, uint flags, int x, int y, int reserved, nint hwnd, nint rect);
    [DllImport("user32.dll")] internal static extern bool DestroyMenu(nint menu);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] internal static extern bool Shell_NotifyIcon(uint message, ref NOTIFYICONDATA data);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] internal struct NOTIFYICONDATA
    {
        public uint Size; public nint Window; public uint Id, Flags, Callback; public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public uint Timeout;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Title;
        public uint InfoFlags; public Guid Guid; public nint BalloonIcon;
    }
}

public sealed partial class ShellIntegration : IDisposable
{
#if !MSIX
    public static readonly uint WakeMessage = Native.RegisterWindowMessage("NcerLauncher.Wake.1");
#endif
    private readonly uint taskbarCreated = Native.RegisterWindowMessage("TaskbarCreated");
    private readonly nint hwnd;
    private readonly Native.SubclassProc callback;
    private Native.NOTIFYICONDATA tray;
    private bool perPixelTransparency;
    public event Action? Toggle, Open, Settings, Refresh, Exit, DisplayChanged, AppearanceChanged;
    private readonly Func<string, string> text;

    public ShellIntegration(nint handle, Func<string, string> text)
    {
        this.text = text;
        hwnd = handle; callback = WindowProc;
        Native.SetWindowSubclass(hwnd, callback, 1, 0);
        tray = new() { Size = (uint)Marshal.SizeOf<Native.NOTIFYICONDATA>(), Window = hwnd, Id = 1, Flags = 7, Callback = 0x8001, Tip = text("TrayTitle"), Info = "", Title = "", Icon = Native.LoadImage(0, Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"), 1, 32, 32, 0x10) };
        Native.Shell_NotifyIcon(0, ref tray);
    }
    public bool SetHotkey(uint modifiers, uint key)
    {
        Native.UnregisterHotKey(hwnd, 1);
        return Native.RegisterHotKey(hwnd, 1, modifiers | 0x4000, key);
    }
    internal bool SetPerPixelTransparency(bool enabled)
    {
        if (enabled == perPixelTransparency) return true;
        if (!Native.SetPerPixelTransparency(hwnd, enabled)) return false;
        perPixelTransparency = enabled;
        if (enabled) Native.ClearClientAlpha(hwnd);
        return true;
    }
    private nint WindowProc(nint h, uint msg, nint w, nint l, nuint id, nuint data)
    {
        if (msg == 0x83 && w != 0) return 0; // WM_NCCALCSIZE: client fills the entire borderless window
        if (msg == 0x85) return 0; // WM_NCPAINT: no legacy border
        if (msg == 0x86) return 1; // WM_NCACTIVATE: prevent inactive non-client painting
        if (perPixelTransparency && msg == 0x14 && Native.ClearClientAlpha(h, w)) return 1; // WM_ERASEBKGND
        if (perPixelTransparency && msg == 0x031e) Native.SetPerPixelTransparency(h, true); // WM_DWMCOMPOSITIONCHANGED
        if (msg == 0x7c && (w == -16 || w == -20)) // WM_STYLECHANGING
        {
            var result = Native.DefSubclassProc(h, msg, w, l);
            var styles = Marshal.PtrToStructure<Native.STYLESTRUCT>(l);
            if (w == -16) styles.NewStyle &= ~0x00c40000u;
            else
            {
                styles.NewStyle &= ~0x00020301u;
                styles.NewStyle = (styles.NewStyle | 0x80u) & ~0x40000u;
            }
            Marshal.StructureToPtr(styles, l, false);
            return result;
        }
#if !MSIX
        if (msg == WakeMessage) { Open?.Invoke(); return 0; }
#endif
        if (msg == taskbarCreated) Native.Shell_NotifyIcon(0, ref tray);
        if (msg == 0x312) { Toggle?.Invoke(); return 0; }
        if (msg == 0x7e || msg == 0x2e0) DisplayChanged?.Invoke();
        if (msg == 0x1a || msg == 0x31a) AppearanceChanged?.Invoke();
        if (msg == 0x8001)
        {
            if (l == 0x202) Open?.Invoke();
            if (l == 0x205)
            {
                Native.GetCursorPos(out var pt); Native.SetForegroundWindow(hwnd);
                var menu = Native.CreatePopupMenu();
                if (menu == 0) return 0;
                var icons = new List<nint>();
                int command;
                try
                {
                    Native.AppendMenu(menu, 0, 1, text("OpenLauncher"));
                    Native.AppendMenu(menu, 0, 2, text("Settings"));
                    Native.AppendMenu(menu, 0, 3, text("RefreshApps"));
                    Native.AppendMenu(menu, 0, 4, text("Exit"));
                    try { AddTrayMenuIcons(menu, icons); }
                    catch (Exception ex) when (ex is ExternalException or ArgumentException) { }
                    command = Native.TrackPopupMenu(menu, 0x100 | 0x2, pt.X, pt.Y, 0, hwnd, 0);
                }
                finally
                {
                    Native.DestroyMenu(menu);
                    foreach (var icon in icons) Native.DeleteObject(icon);
                }
                if (command == 1) Open?.Invoke(); if (command == 2) Settings?.Invoke(); if (command == 3) Refresh?.Invoke(); if (command == 4) Exit?.Invoke();
            }
            return 0;
        }
        return Native.DefSubclassProc(h, msg, w, l);
    }
    partial void AddTrayMenuIcons(nint menu, List<nint> icons);

    public void Dispose() { Native.UnregisterHotKey(hwnd, 1); Native.Shell_NotifyIcon(2, ref tray); Native.RemoveWindowSubclass(hwnd, callback, 1); Native.DestroyIcon(tray.Icon); }
}

