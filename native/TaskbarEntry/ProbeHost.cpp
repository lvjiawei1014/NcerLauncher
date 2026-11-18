#include "Probe.h"
#include <xamlom.h>
#include <filesystem>
#include <iostream>

int wmain(int argc, wchar_t** argv) {
    if (argc != 3) { std::wcerr << L"Usage: NcerTaskbarProbe <absolute DLL path> <absolute log path>\n"; return 2; }
    if (!std::filesystem::path(argv[1]).is_absolute() || !std::filesystem::path(argv[2]).is_absolute()) return 2;
    HWND taskbar = FindWindowW(L"Shell_TrayWnd", nullptr);
    DWORD pid = 0, session = 0, ownSession = 0;
    GetWindowThreadProcessId(taskbar, &pid);
    if (!pid || !ProcessIdToSessionId(pid, &session) || !ProcessIdToSessionId(GetCurrentProcessId(), &ownSession) || session != ownSession) return 3;
    HANDLE stop = CreateEventW(nullptr, TRUE, FALSE, StopEvent(pid).c_str());
    if (!stop || GetLastError() == ERROR_ALREADY_EXISTS) return 4;
    auto module = LoadLibraryExW(L"Windows.UI.Xaml.dll", nullptr, LOAD_LIBRARY_SEARCH_SYSTEM32);
    auto initialize = module ? reinterpret_cast<decltype(&InitializeXamlDiagnosticsEx)>(GetProcAddress(module, "InitializeXamlDiagnosticsEx")) : nullptr;
    if (!initialize) { CloseHandle(stop); return 5; }
    CoInitializeEx(nullptr, COINIT_MULTITHREADED);
    HRESULT hr = initialize(L"VisualDiagConnection1", pid, nullptr, argv[1], EntryClsid, argv[2]);
    std::wcout << L"Explorer PID=" << pid << L" Initialize HRESULT=0x" << std::hex << static_cast<unsigned long>(hr) << std::endl;
    if (SUCCEEDED(hr)) Sleep(5000);
    SetEvent(stop);
    Sleep(1000);
    CloseHandle(stop);
    CoUninitialize();
    return SUCCEEDED(hr) ? 0 : 1;
}
