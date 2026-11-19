using System.Runtime.InteropServices;

namespace NcerLauncher.Services;

// Installed only while the launcher is visible. Never consumes the click, so
// the desktop or application behind the launcher receives it normally.
internal sealed class OutsideClickMonitor(nint window, Action outsideClick) : IDisposable
{
    private delegate nint MouseProc(int code, nint message, nint data);
    private MouseProc? callback;
    private nint hook;
    internal bool IsRunning => hook != 0;

    public void Start()
    {
        if (hook != 0) return;
        callback = OnMouse;
        hook = SetWindowsHookEx(14, callback, 0, 0); // WH_MOUSE_LL
    }

    private nint OnMouse(int code, nint message, nint data)
    {
        if (code >= 0 && message is 0x201 or 0x204 or 0x207 or 0x20b)
            CheckPointerDown(Marshal.PtrToStructure<Native.POINT>(data));
        return CallNextHookEx(0, code, message, data);
    }

    internal void CheckPointerDown(Native.POINT point)
    {
        nint target = WindowFromPoint(point);
        // Owned popup menus and native file pickers belong to the launcher.
        if (target != window && GetAncestor(target, 3) != window)
            outsideClick();
    }

    public void Dispose()
    {
        if (hook != 0) UnhookWindowsHookEx(hook);
        hook = 0;
        callback = null;
    }

    [DllImport("user32.dll")] private static extern nint SetWindowsHookEx(int id, MouseProc callback, nint module, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] private static extern nint CallNextHookEx(nint hook, int code, nint message, nint data);
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(Native.POINT point);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint flags);
}
