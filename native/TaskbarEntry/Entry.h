#pragma once
#include <windows.h>
#include <string>
#include <vector>

inline constexpr CLSID TaskbarEntryClsid = {0xc68ab73e, 0xcf08, 0x4d44, {0xa3, 0x65, 0x73, 0x82, 0xf7, 0x86, 0x45, 0x19}};
inline std::wstring EventName(DWORD host, wchar_t const* suffix) {
    return L"Local\\NcerLauncher.Taskbar.1." + std::to_wstring(host) + L"." + suffix;
}
inline std::vector<std::wstring> Split(std::wstring const& text) {
    std::vector<std::wstring> parts;
    size_t start = 0, end;
    while ((end = text.find(L'\n', start)) != std::wstring::npos) { parts.push_back(text.substr(start, end - start)); start = end + 1; }
    parts.push_back(text.substr(start));
    return parts;
}
inline bool IsPrimaryBottomTaskbar(HWND taskbar) {
    RECT rect{};
    MONITORINFO info{sizeof(info)};
    if (!IsWindow(taskbar) || !GetWindowRect(taskbar, &rect) || !GetMonitorInfoW(MonitorFromWindow(taskbar, MONITOR_DEFAULTTONEAREST), &info)) return false;
    return (info.dwFlags & MONITORINFOF_PRIMARY) && rect.right - rect.left > rect.bottom - rect.top && rect.top >= info.rcMonitor.top + (info.rcMonitor.bottom - info.rcMonitor.top) / 2;
}
