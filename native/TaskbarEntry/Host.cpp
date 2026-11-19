#include "Entry.h"
#include <xamlom.h>
#include <tlhelp32.h>
#include <sddl.h>
#include <filesystem>
#include <iostream>
#include <memory>

struct Handle {
    HANDLE value{};
    ~Handle() { if (value && value != INVALID_HANDLE_VALUE) CloseHandle(value); }
    operator HANDLE() const { return value; }
};
static std::wstring TaskbarVersion(DWORD pid) {
    Handle snapshot{CreateToolhelp32Snapshot(TH32CS_SNAPMODULE | TH32CS_SNAPMODULE32, pid)};
    MODULEENTRY32W entry{sizeof(entry)};
    if (snapshot.value == INVALID_HANDLE_VALUE || !Module32FirstW(snapshot, &entry)) return L"";
    do {
        if (_wcsicmp(entry.szModule, L"Taskbar.View.dll")) continue;
        DWORD size = GetFileVersionInfoSizeW(entry.szExePath, nullptr);
        std::vector<BYTE> data(size);
        if (!size || !GetFileVersionInfoW(entry.szExePath, 0, size, data.data())) return L"";
        VS_FIXEDFILEINFO* info = nullptr; UINT length = 0;
        if (!VerQueryValueW(data.data(), L"\\", reinterpret_cast<void**>(&info), &length) || length < sizeof(*info)) return L"";
        return std::to_wstring(HIWORD(info->dwFileVersionMS)) + L"." + std::to_wstring(LOWORD(info->dwFileVersionMS)) + L"." + std::to_wstring(HIWORD(info->dwFileVersionLS)) + L"." + std::to_wstring(LOWORD(info->dwFileVersionLS));
    } while (Module32NextW(snapshot, &entry));
    return L"";
}
static bool Send(std::wstring const& pipe, char command, ULONGLONG pressed) {
    Handle connection{CreateFileW((L"\\\\.\\pipe\\" + pipe).c_str(), GENERIC_WRITE, 0, nullptr, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, nullptr)};
    if (connection.value == INVALID_HANDLE_VALUE) return false;
    Handle done{CreateEventW(nullptr, TRUE, FALSE, nullptr)};
    OVERLAPPED operation{}; operation.hEvent = done;
    char payload[1 + sizeof(pressed)]{command};
    DWORD length = 1;
    if (command == 'T') {
        memcpy(payload + 1, &pressed, sizeof(pressed));
        length = sizeof(payload);
    }
    DWORD written = 0;
    if (WriteFile(connection, payload, length, &written, &operation)) return written == length;
    if (GetLastError() != ERROR_IO_PENDING) return false;
    if (WaitForSingleObject(done, 1000) != WAIT_OBJECT_0) { CancelIoEx(connection, &operation); GetOverlappedResult(connection, &operation, &written, TRUE); return false; }
    return GetOverlappedResult(connection, &operation, &written, FALSE) && written == length;
}
static void Activate(DWORD parent, std::wstring const& pipe, std::wstring const& launcher, char command, ULONGLONG pressed = 0) {
    AllowSetForegroundWindow(parent);
    if (Send(pipe, command, pressed) || command == 'D' || command == 'T') return;
    std::wstring args = L"\"" + launcher + L"\" " + (command == 'S' ? L"--settings" : L"--open --monitor=primary");
    STARTUPINFOW startup{sizeof(startup)}; PROCESS_INFORMATION process{};
    if (CreateProcessW(launcher.c_str(), args.data(), nullptr, nullptr, FALSE, 0, nullptr, std::filesystem::path(launcher).parent_path().c_str(), &startup, &process)) {
        AllowSetForegroundWindow(process.dwProcessId); CloseHandle(process.hThread); CloseHandle(process.hProcess);
    }
}
int wmain(int argc, wchar_t** argv) try {
    // Inputs are passed as individual ProcessStartInfo.ArgumentList entries by the launcher.
    if (argc != 6 && argc != 7) { std::wcerr << L"Usage: NcerTaskbarHost <parent PID> <pipe> <DLL> <icon URI> <launcher> [validation directory]\n"; return 2; }
    DWORD parentId = std::stoul(argv[1]);
    if (!std::filesystem::path(argv[3]).is_absolute() || !std::filesystem::path(argv[5]).is_absolute()) return 2;
    Handle parent{OpenProcess(SYNCHRONIZE | PROCESS_QUERY_LIMITED_INFORMATION, FALSE, parentId)};
    if (!parent.value) return 3;
    DWORD parentSession{}, ownSession{};
    if (!ProcessIdToSessionId(parentId, &parentSession) || !ProcessIdToSessionId(GetCurrentProcessId(), &ownSession) || parentSession != ownSession) return 3;
    Handle token;
    if (!OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &token.value)) return 3;
    DWORD size = 0; GetTokenInformation(token, TokenUser, nullptr, 0, &size);
    std::vector<BYTE> tokenData(size);
    if (!GetTokenInformation(token, TokenUser, tokenData.data(), size, &size)) return 3;
    wchar_t* sid = nullptr;
    if (!ConvertSidToStringSidW(reinterpret_cast<TOKEN_USER*>(tokenData.data())->User.Sid, &sid)) return 3;
    std::wstring descriptor = L"D:P(A;;GA;;;" + std::wstring(sid) + L")"; LocalFree(sid);
    PSECURITY_DESCRIPTOR security = nullptr;
    if (!ConvertStringSecurityDescriptorToSecurityDescriptorW(descriptor.c_str(), SDDL_REVISION_1, &security, nullptr)) return 3;
    SECURITY_ATTRIBUTES attributes{sizeof(attributes), security, FALSE};
    Handle stop{CreateEventW(&attributes, TRUE, FALSE, EventName(GetCurrentProcessId(), L"stop").c_str())};
    Handle ready{CreateEventW(&attributes, FALSE, FALSE, EventName(GetCurrentProcessId(), L"ready").c_str())};
    Handle removed{CreateEventW(&attributes, FALSE, FALSE, EventName(GetCurrentProcessId(), L"removed").c_str())};
    Handle fault{CreateEventW(&attributes, FALSE, FALSE, EventName(GetCurrentProcessId(), L"fault").c_str())};
    Handle open{CreateEventW(&attributes, FALSE, FALSE, EventName(GetCurrentProcessId(), L"open").c_str())};
    Handle settings{CreateEventW(&attributes, FALSE, FALSE, EventName(GetCurrentProcessId(), L"settings").c_str())};
    Handle disable{CreateEventW(&attributes, FALSE, FALSE, EventName(GetCurrentProcessId(), L"disable").c_str())};
    Handle toggle{CreateEventW(&attributes, FALSE, FALSE, EventName(GetCurrentProcessId(), L"toggle").c_str())};
    Handle timestamp{CreateFileMappingW(INVALID_HANDLE_VALUE, &attributes, PAGE_READWRITE, 0, sizeof(LONG64), EventName(GetCurrentProcessId(), L"timestamp").c_str())};
    LocalFree(security);
    if (!toggle.value || !timestamp.value) return 4;
    auto unmap = [](LONG64* view) { if (view) UnmapViewOfFile(view); };
    std::unique_ptr<LONG64, decltype(unmap)> pressed(static_cast<LONG64*>(MapViewOfFile(timestamp, FILE_MAP_WRITE, 0, 0, sizeof(LONG64))), unmap);
    if (!pressed) return 4;
    for (HANDLE handle : {stop.value, ready.value, removed.value, fault.value, open.value, settings.value, disable.value}) if (!handle) return 4;
    auto module = LoadLibraryExW(L"Windows.UI.Xaml.dll", nullptr, LOAD_LIBRARY_SEARCH_SYSTEM32);
    auto initialize = module ? reinterpret_cast<decltype(&InitializeXamlDiagnosticsEx)>(GetProcAddress(module, "InitializeXamlDiagnosticsEx")) : nullptr;
    if (!initialize) { std::wcout << L"STATE Fault\n" << std::flush; return 5; }
    CoInitializeEx(nullptr, COINIT_MULTITHREADED);
    DWORD attachedPid = 0;
    ULONGLONG deadline = GetTickCount64() + 15000;
    bool attached = false, active = false;
    unsigned restarts = 0;
    ULONGLONG restartWindow = GetTickCount64();
    std::wstring config = std::to_wstring(GetCurrentProcessId()) + L"\n" + argv[4] + L"\n" + (argc == 7 ? argv[6] : L"");
    HANDLE events[]{stop, parent, fault, disable, open, settings, ready, toggle};
    std::wcout << L"STATE Starting\n" << std::flush;
    for (;;) {
        DWORD result = WaitForMultipleObjects(8, events, FALSE, 250);
        if (result == WAIT_FAILED || result == WAIT_OBJECT_0 || result == WAIT_OBJECT_0 + 1) break;
        if (result == WAIT_OBJECT_0 + 2) { std::wcout << L"STATE Fault\n" << std::flush; break; }
        if (result == WAIT_OBJECT_0 + 3) { Activate(parentId, argv[2], argv[5], 'D'); std::wcout << L"STATE Disabled\n" << std::flush; break; }
        if (result == WAIT_OBJECT_0 + 4) Activate(parentId, argv[2], argv[5], 'P');
        if (result == WAIT_OBJECT_0 + 5) Activate(parentId, argv[2], argv[5], 'S');
        if (result == WAIT_OBJECT_0 + 6) { active = true; std::wcout << L"STATE Enabled\n" << std::flush; }
        if (result == WAIT_OBJECT_0 + 7) {
            LONG64 click = InterlockedExchange64(pressed.get(), 0);
            if (click != 0) Activate(parentId, argv[2], argv[5], 'T', click < 0 ? 0 : click);
        }
        HWND taskbar = FindWindowW(L"Shell_TrayWnd", nullptr);
        DWORD pid{}; GetWindowThreadProcessId(taskbar, &pid);
        if (pid && !IsPrimaryBottomTaskbar(taskbar)) { std::wcout << L"STATE Incompatible\n" << std::flush; break; }
        if (!pid && active) { active = false; deadline = GetTickCount64() + 15000; std::wcout << L"STATE Starting\n" << std::flush; }
        if (pid && pid != attachedPid) {
            DWORD targetSession{};
            if (!ProcessIdToSessionId(pid, &targetSession) || targetSession != ownSession) break;
            if (attachedPid) {
                if (GetTickCount64() - restartWindow > 60000) { restarts = 0; restartWindow = GetTickCount64(); }
                if (++restarts >= 3) { std::wcout << L"STATE Fault\n" << std::flush; break; }
                active = false; deadline = GetTickCount64() + 15000;
                ResetEvent(ready); ResetEvent(removed); ResetEvent(fault);
                std::wcout << L"STATE Starting\n" << std::flush;
            }
            if (!IsPrimaryBottomTaskbar(taskbar) || TaskbarVersion(pid) != L"2609.12001.100.0") { std::wcout << L"STATE Incompatible\n" << std::flush; break; }
            HRESULT hr = initialize(L"VisualDiagConnection1", pid, nullptr, argv[3], TaskbarEntryClsid, config.c_str());
            std::wcout << L"DIAGNOSTIC Attach 0x" << std::hex << static_cast<unsigned long>(hr) << std::dec << L"\n" << std::flush;
            if (FAILED(hr)) { std::wcout << L"STATE Fault\n" << std::flush; break; }
            attachedPid = pid; attached = true;
        }
        if (!active && GetTickCount64() > deadline) { std::wcout << L"STATE Fault\n" << std::flush; break; }
    }
    SetEvent(stop);
    if (attached && WaitForSingleObject(removed, 3000) != WAIT_OBJECT_0) std::wcout << L"DIAGNOSTIC Removal unconfirmed\n" << std::flush;
    CoUninitialize();
    return 0;
} catch (...) { std::wcout << L"STATE Fault\n" << std::flush; return 1; }
