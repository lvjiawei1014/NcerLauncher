// Deliberately read-only: establish the diagnostics connection before editing Shell UI.
#include "Probe.h"
#include <ocidl.h>
#include <xamlom.h>
#include <winrt/base.h>
#undef GetCurrentTime
#include <winrt/Windows.Foundation.h>
#include <winrt/Windows.Foundation.Collections.h>
#include <winrt/Windows.UI.Xaml.h>
#include <winrt/Windows.UI.Xaml.Controls.h>
#include <winrt/Windows.UI.Xaml.Controls.Primitives.h>
#include <winrt/Windows.UI.Xaml.Media.h>
#include <winrt/Windows.UI.Core.h>
#include <mutex>
#include <thread>

static std::mutex logMutex;
static std::wstring logPath;
static void Log(std::wstring const& message) noexcept {
    std::lock_guard guard(logMutex);
    HANDLE file = CreateFileW(logPath.c_str(), FILE_APPEND_DATA, FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr, OPEN_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (file == INVALID_HANDLE_VALUE) return;
    auto text = winrt::to_string(message + L"\r\n");
    DWORD written;
    WriteFile(file, text.data(), static_cast<DWORD>(text.size()), &written, nullptr);
    CloseHandle(file);
}

struct Watcher : winrt::implements<Watcher, IVisualTreeServiceCallback2> {
    winrt::com_ptr<IXamlDiagnostics> diagnostics;
#ifdef NCER_LAYOUT_PROBE
    bool queued = false;
    winrt::Windows::UI::Xaml::Controls::Grid grid{nullptr};
    winrt::Windows::UI::Xaml::FrameworkElement repeater{nullptr};
    winrt::Windows::UI::Xaml::Controls::Button button{nullptr};
    winrt::Windows::UI::Xaml::DispatcherTimer timer{nullptr};
    winrt::Windows::Foundation::IInspectable originalMargin{nullptr};
    void Insert(winrt::Windows::UI::Xaml::Controls::Grid target) {
        using namespace winrt::Windows::UI::Xaml;
        grid = target;
        for (auto const& child : grid.Children()) {
            auto element = child.try_as<FrameworkElement>();
            if (element && element.Name() == L"TaskbarFrameRepeater") repeater = element;
        }
        if (!repeater) { Log(L"Missing repeater; no mutation"); return; }
        auto margin = repeater.Margin();
        originalMargin = repeater.ReadLocalValue(FrameworkElement::MarginProperty());
        Log(L"Before: grid width=" + std::to_wstring(grid.ActualWidth()) + L" repeater=" + std::to_wstring(repeater.ActualWidth()) + L" left=" + std::to_wstring(margin.Left));
        button = Controls::Button();
        button.Name(L"NcerTaskbarProbeButton");
        button.Content(winrt::box_value(L"N"));
        button.Width(48);
        button.HorizontalAlignment(HorizontalAlignment::Left);
        button.VerticalAlignment(VerticalAlignment::Stretch);
        button.Click([](auto&&, auto&&) { Log(L"Button invoked"); });
        grid.Children().Append(button);
        margin.Left += 48;
        repeater.Margin(margin);
        grid.UpdateLayout();
        Log(L"Inserted: button width=" + std::to_wstring(button.ActualWidth()) + L" height=" + std::to_wstring(button.ActualHeight()) + L" repeater=" + std::to_wstring(repeater.ActualWidth()));
        timer = DispatcherTimer();
        timer.Interval(std::chrono::seconds(4));
        timer.Tick([self = get_strong()](auto&&, auto&&) { self->Restore(); });
        timer.Start();
    }
    void Restore() noexcept {
        try {
            if (timer) { timer.Stop(); timer = nullptr; }
            uint32_t index = 0;
            if (grid && button && grid.Children().IndexOf(button, index)) grid.Children().RemoveAt(index);
            if (repeater) {
                if (originalMargin == winrt::Windows::UI::Xaml::DependencyProperty::UnsetValue()) repeater.ClearValue(winrt::Windows::UI::Xaml::FrameworkElement::MarginProperty());
                else repeater.SetValue(winrt::Windows::UI::Xaml::FrameworkElement::MarginProperty(), originalMargin);
                grid.UpdateLayout();
                Log(L"Restored: repeater=" + std::to_wstring(repeater.ActualWidth()) + L" left=" + std::to_wstring(repeater.Margin().Left));
            }
            button = nullptr; repeater = nullptr; grid = nullptr; originalMargin = nullptr;
        } catch (...) { Log(L"RESTORE FAILED"); }
    }
#endif
    HRESULT STDMETHODCALLTYPE OnVisualTreeChange(ParentChildRelation relation, VisualElement element, VisualMutationType mutation) noexcept override {
        try {
            if (mutation != Add) return S_OK;
            std::wstring type = element.Type ? element.Type : L"";
            std::wstring name = element.Name ? element.Name : L"";
            Log(std::to_wstring(element.Handle) + L" parent=" + std::to_wstring(relation.Parent) + L" " + type + L" name=" + name);
#ifdef NCER_LAYOUT_PROBE
            if (!queued && type == L"Windows.UI.Xaml.Controls.Grid" && name == L"RootGrid") {
                winrt::Windows::Foundation::IInspectable parent{nullptr}, current{nullptr};
                winrt::check_hresult(diagnostics->GetIInspectableFromHandle(relation.Parent, reinterpret_cast<::IInspectable**>(winrt::put_abi(parent))));
                if (winrt::get_class_name(parent) != L"Taskbar.TaskbarFrame") return S_OK;
                winrt::check_hresult(diagnostics->GetIInspectableFromHandle(element.Handle, reinterpret_cast<::IInspectable**>(winrt::put_abi(current))));
                auto target = current.as<winrt::Windows::UI::Xaml::Controls::Grid>();
                queued = true;
                target.Dispatcher().RunAsync(winrt::Windows::UI::Core::CoreDispatcherPriority::Normal, [self = get_strong(), target] {
                    try { self->Insert(target); } catch (...) { Log(L"Insert failed HRESULT=" + std::to_wstring(static_cast<unsigned long>(winrt::to_hresult()))); self->Restore(); }
                });
            }
#endif
        } catch (...) { Log(L"Callback failed"); }
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE OnElementStateChanged(InstanceHandle, VisualElementState, LPCWSTR) noexcept override { return S_OK; }
};

struct Tap : winrt::implements<Tap, IObjectWithSite> {
    winrt::com_ptr<IUnknown> site;
    HRESULT STDMETHODCALLTYPE SetSite(IUnknown* value) noexcept override {
        try {
            site.copy_from(value);
            if (!value) return S_OK;
            auto diagnostics = site.as<IXamlDiagnostics>();
            BSTR data = nullptr;
            winrt::check_hresult(diagnostics->GetInitializationData(&data));
            logPath = data ? data : L"";
            SysFreeString(data);
            Log(L"SetSite connected");
            // Advise can call back synchronously; never block the SetSite call.
            auto service = site.as<IVisualTreeService3>();
            std::thread([service, diagnostics] {
                try {
                    winrt::init_apartment(winrt::apartment_type::multi_threaded);
                    auto watcher = winrt::make_self<Watcher>();
                    watcher->diagnostics = diagnostics;
                    HRESULT hr = service->AdviseVisualTreeChange(watcher.get());
                    Log(L"Advise result=" + std::to_wstring(static_cast<unsigned long>(hr)));
                    if (SUCCEEDED(hr)) {
                        HANDLE stop = OpenEventW(SYNCHRONIZE, FALSE, StopEvent(GetCurrentProcessId()).c_str());
                        if (stop) { WaitForSingleObject(stop, 15000); CloseHandle(stop); }
                        Log(L"Unadvise result=" + std::to_wstring(static_cast<unsigned long>(service->UnadviseVisualTreeChange(watcher.get()))));
                    }
                    winrt::uninit_apartment();
                } catch (...) { Log(L"Watch failed HRESULT=" + std::to_wstring(static_cast<unsigned long>(winrt::to_hresult()))); }
            }).detach();
            return S_OK;
        } catch (...) { return winrt::to_hresult(); }
    }
    HRESULT STDMETHODCALLTYPE GetSite(REFIID iid, void** result) noexcept override {
        if (!result) return E_POINTER;
        *result = nullptr;
        return site ? site->QueryInterface(iid, result) : E_FAIL;
    }
};

struct Factory : winrt::implements<Factory, IClassFactory> {
    HRESULT STDMETHODCALLTYPE CreateInstance(IUnknown* outer, REFIID iid, void** result) noexcept override {
        if (!result) return E_POINTER;
        *result = nullptr;
        if (outer) return CLASS_E_NOAGGREGATION;
        try { return winrt::make<Tap>().as(iid, result); } catch (...) { return winrt::to_hresult(); }
    }
    HRESULT STDMETHODCALLTYPE LockServer(BOOL) noexcept override { return S_OK; }
};

STDAPI DllGetClassObject(REFCLSID clsid, REFIID iid, void** result) {
    if (!result) return E_POINTER;
    *result = nullptr;
    if (clsid != EntryClsid) return CLASS_E_CLASSNOTAVAILABLE;
    try { return winrt::make<Factory>().as(iid, result); } catch (...) { return winrt::to_hresult(); }
}
// Leave the diagnostics DLL inert until Explorer exits; no unsafe live unloading.
STDAPI DllCanUnloadNow() { return S_FALSE; }
