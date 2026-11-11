using System.Runtime.InteropServices;

namespace NcerLauncher.Services;

internal static class Native
{
    [StructLayout(LayoutKind.Sequential)] internal struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] internal struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] internal struct MONITORINFO { public uint Size; public RECT Monitor, Work; public uint Flags; }
    [DllImport("user32.dll")] internal static extern bool GetCursorPos(out POINT point);
    [DllImport("user32.dll")] internal static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32.dll")] internal static extern nint MonitorFromPoint(POINT pt, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern bool GetMonitorInfo(nint monitor, ref MONITORINFO info);
    [DllImport("user32.dll")] internal static extern bool SetForegroundWindow(nint hwnd);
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

public sealed class ShellIntegration : IDisposable
{
    public static readonly uint WakeMessage = Native.RegisterWindowMessage("NcerLauncher.Wake.1");
    private readonly uint taskbarCreated = Native.RegisterWindowMessage("TaskbarCreated");
    private readonly nint hwnd;
    private readonly Native.SubclassProc callback;
    private Native.NOTIFYICONDATA tray;
    public event Action? Toggle, Open, Settings, Refresh, Exit, DisplayChanged, AppearanceChanged;
    public ShellIntegration(nint handle)
    {
        hwnd = handle; callback = WindowProc;
        Native.SetWindowSubclass(hwnd, callback, 1, 0);
        tray = new() { Size = (uint)Marshal.SizeOf<Native.NOTIFYICONDATA>(), Window = hwnd, Id = 1, Flags = 7, Callback = 0x8001, Tip = "NcerLauncher · 应用启动台", Info = "", Title = "", Icon = Native.LoadImage(0, Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"), 1, 32, 32, 0x10) };
        Native.Shell_NotifyIcon(0, ref tray);
    }
    public bool SetHotkey(uint modifiers, uint key)
    {
        Native.UnregisterHotKey(hwnd, 1);
        return Native.RegisterHotKey(hwnd, 1, modifiers | 0x4000, key);
    }
    private nint WindowProc(nint h, uint msg, nint w, nint l, nuint id, nuint data)
    {
        if (msg == WakeMessage) { Open?.Invoke(); return 0; }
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
                Native.AppendMenu(menu, 0, 1, "打开启动台"); Native.AppendMenu(menu, 0, 2, "设置"); Native.AppendMenu(menu, 0, 3, "刷新应用"); Native.AppendMenu(menu, 0, 4, "退出");
                int command = Native.TrackPopupMenu(menu, 0x100 | 0x2, pt.X, pt.Y, 0, hwnd, 0);
                Native.DestroyMenu(menu);
                if (command == 1) Open?.Invoke(); if (command == 2) Settings?.Invoke(); if (command == 3) Refresh?.Invoke(); if (command == 4) Exit?.Invoke();
            }
            return 0;
        }
        return Native.DefSubclassProc(h, msg, w, l);
    }
    public void Dispose() { Native.UnregisterHotKey(hwnd, 1); Native.Shell_NotifyIcon(2, ref tray); Native.RemoveWindowSubclass(hwnd, callback, 1); Native.DestroyIcon(tray.Icon); }
}
