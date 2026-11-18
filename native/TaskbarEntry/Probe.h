#pragma once
#include <windows.h>
#include <string>

inline constexpr CLSID EntryClsid = {0x4cffeb34, 0x9d54, 0x44b1, {0xb1, 0xb7, 0x46, 0x6a, 0xcb, 0x23, 0xa2, 0x83}};
inline std::wstring StopEvent(DWORD pid) { return L"Local\\NcerLauncher.TaskbarProbe.Stop." + std::to_wstring(pid); }
