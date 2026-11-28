#include "Entry.h"
#include <ocidl.h>
#include <xamlom.h>
#include <windows.ui.xaml.hosting.desktopwindowxamlsource.h>
#include <winrt/base.h>
#undef GetCurrentTime
#include <winrt/Windows.Foundation.h>
#include <winrt/Windows.Foundation.Collections.h>
#include <winrt/Windows.UI.Core.h>
#include <winrt/Windows.UI.Input.h>
#include <winrt/Windows.UI.h>
#include <winrt/Windows.UI.Xaml.h>
#include <winrt/Windows.UI.Xaml.Hosting.h>
#include <winrt/Windows.UI.Xaml.Controls.h>
#include <winrt/Windows.UI.Xaml.Controls.Primitives.h>
#include <winrt/Windows.UI.Xaml.Automation.h>
#include <winrt/Windows.UI.Xaml.Automation.Peers.h>
#include <winrt/Windows.UI.Xaml.Automation.Provider.h>
#include <winrt/Windows.UI.Xaml.Input.h>
#include <winrt/Windows.UI.Xaml.Media.h>
#include <winrt/Windows.UI.Xaml.Media.Imaging.h>
#include <winrt/Windows.Storage.h>
#include <winrt/Windows.Storage.Streams.h>
#include <winrt/Windows.Graphics.Imaging.h>
#include <atomic>
#include <map>
#include <memory>
#include <thread>
#include <fstream>
#include <filesystem>
#include <mutex>
#include <utility>

namespace xaml = winrt::Windows::UI::Xaml;
namespace controls = xaml::Controls;
namespace foundation = winrt::Windows::Foundation;

struct Session {
    DWORD hostId{};
    HANDLE stop{}, ready{}, fault{}, removed{}, open{}, settings{}, disable{}, toggle{}, hostProcess{};
    LONG64* pressed{};
    std::wstring icon;
    std::wstring validationDirectory;
    std::atomic_bool stopping{false};
    std::atomic_int views{0};
    ~Session() { if (pressed) UnmapViewOfFile(pressed); for (auto handle : {stop, ready, fault, removed, open, settings, disable, toggle, hostProcess}) if (handle) CloseHandle(handle); }
    bool Stopping() const { return stopping || WaitForSingleObject(stop, 0) == WAIT_OBJECT_0 || WaitForSingleObject(hostProcess, 0) == WAIT_OBJECT_0; }
    void Fail() { stopping = true; SetEvent(fault); }
    void ReportFailure(char const* stage, HRESULT code) const noexcept {
        if (validationDirectory.empty()) return;
        try {
            std::ofstream report(std::filesystem::path(validationDirectory) / L"native-error.txt", std::ios::app);
            report << stage << ": HRESULT=0x" << std::hex << static_cast<unsigned long>(code) << '\n';
        } catch (...) {}
    }
};

// All XAML references are created, used and released on the taskbar UI thread.
struct EntryView : std::enable_shared_from_this<EntryView> {
    std::shared_ptr<Session> session;
    HWND taskbar{};
    winrt::weak_ref<controls::Grid> candidate;
    controls::Grid grid{nullptr};
    xaml::FrameworkElement repeater{nullptr};
    controls::Button button{nullptr};
    xaml::DispatcherTimer timer{nullptr};
    foundation::IInspectable originalMargin{nullptr};
    foundation::IInspectable pointerPressed{nullptr}, pointerReleased{nullptr};
    winrt::event_token tick{}, click{}, rightTap{};
    LONG64 mousePressedAt = -1;
    bool changedMargin = false;
    xaml::Thickness baselineMargin{};
    winrt::fire_and_forget Validate() {
        auto self = shared_from_this();
        winrt::apartment_context ui;
        try {
            co_await winrt::resume_after(std::chrono::milliseconds(500));
            co_await ui;
            if (!button || session->Stopping()) co_return;
            xaml::Media::Imaging::RenderTargetBitmap capture;
            co_await capture.RenderAsync(grid);
            auto buffer = co_await capture.GetPixelsAsync();
            auto folder = co_await winrt::Windows::Storage::StorageFolder::GetFolderFromPathAsync(session->validationDirectory);
            auto file = co_await folder.CreateFileAsync(L"taskbar-enabled.png", winrt::Windows::Storage::CreationCollisionOption::ReplaceExisting);
            auto stream = co_await file.OpenAsync(winrt::Windows::Storage::FileAccessMode::ReadWrite);
            using namespace winrt::Windows::Graphics::Imaging;
            auto encoder = co_await BitmapEncoder::CreateAsync(BitmapEncoder::PngEncoderId(), stream);
            std::vector<uint8_t> bytes(buffer.Length());
            winrt::Windows::Storage::Streams::DataReader::FromBuffer(buffer).ReadBytes(bytes);
            encoder.SetPixelData(BitmapPixelFormat::Bgra8, BitmapAlphaMode::Premultiplied, capture.PixelWidth(), capture.PixelHeight(), 96, 96, bytes);
            co_await encoder.FlushAsync();
            if (!button || session->Stopping()) co_return;
            double minimum = grid.ActualWidth();
            for (int i = 0; i < xaml::Media::VisualTreeHelper::GetChildrenCount(repeater); ++i) {
                auto child = xaml::Media::VisualTreeHelper::GetChild(repeater, i).try_as<xaml::FrameworkElement>();
                if (!child || child.Visibility() != xaml::Visibility::Visible || child.ActualWidth() == 0) continue;
                auto point = child.TransformToVisual(grid).TransformPoint({0, 0});
                // ItemsRepeater keeps unrealized cache elements far outside its viewport.
                if (point.X + child.ActualWidth() <= 0 || point.X >= grid.ActualWidth() || point.Y + child.ActualHeight() <= 0 || point.Y >= grid.ActualHeight()) continue;
                minimum = (std::min)(minimum, static_cast<double>(point.X));
            }
            std::ofstream report(std::filesystem::path(session->validationDirectory) / L"native-enabled.json");
            report << "{\"buttonWidth\":" << button.ActualWidth() << ",\"buttonHeight\":" << button.ActualHeight() << ",\"leftmostExistingItem\":" << minimum << ",\"gridWidth\":" << grid.ActualWidth() << ",\"repeaterWidth\":" << repeater.ActualWidth() << "}";
            report.close();
            auto peer = xaml::Automation::Peers::ButtonAutomationPeer(button);
            peer.GetPattern(xaml::Automation::Peers::PatternInterface::Invoke).as<xaml::Automation::Provider::IInvokeProvider>().Invoke();
        } catch (...) {
            std::ofstream report(std::filesystem::path(session->validationDirectory) / L"native-error.txt");
            report << "HRESULT=0x" << std::hex << static_cast<unsigned long>(winrt::to_hresult());
            session->Fail();
        }
    }

    void Restore() {
        if (button) {
            button.Click(click);
            button.RightTapped(rightTap);
            if (pointerPressed) button.RemoveHandler(xaml::UIElement::PointerPressedEvent(), pointerPressed);
            if (pointerReleased) {
                button.RemoveHandler(xaml::UIElement::PointerReleasedEvent(), pointerReleased);
                button.RemoveHandler(xaml::UIElement::PointerCanceledEvent(), pointerReleased);
            }
            uint32_t index = 0;
            if (grid && grid.Children().IndexOf(button, index)) grid.Children().RemoveAt(index);
        }
        if (changedMargin && repeater) {
            if (originalMargin == xaml::DependencyProperty::UnsetValue()) repeater.ClearValue(xaml::FrameworkElement::MarginProperty());
            else repeater.SetValue(xaml::FrameworkElement::MarginProperty(), originalMargin);
            if (!session->validationDirectory.empty()) {
                auto margin = repeater.Margin();
                std::ofstream report(std::filesystem::path(session->validationDirectory) / L"native-restored.json");
                report << "{\"marginRestored\":" << ((margin.Left == baselineMargin.Left && margin.Right == baselineMargin.Right && margin.Top == baselineMargin.Top && margin.Bottom == baselineMargin.Bottom) ? "true" : "false") << "}";
            }
        }
        changedMargin = false;
        mousePressedAt = -1;
        pointerPressed = nullptr; pointerReleased = nullptr;
        originalMargin = nullptr; button = nullptr; repeater = nullptr; grid = nullptr;
    }
    void Insert(controls::Grid target) {
        grid = target;
        for (auto const& child : grid.Children()) {
            auto element = child.try_as<xaml::FrameworkElement>();
            if (element && element.Name() == L"TaskbarFrameRepeater") repeater = element;
            if (element && element.Name() == L"NcerTaskbarEntry") throw winrt::hresult_error(E_UNEXPECTED);
        }
        if (!repeater || grid.ActualWidth() < 240) throw winrt::hresult_error(E_NOTIMPL);
        originalMargin = repeater.ReadLocalValue(xaml::FrameworkElement::MarginProperty());
        // Do not replace a binding/resource expression we cannot restore faithfully.
        if (originalMargin != xaml::DependencyProperty::UnsetValue()) (void)winrt::unbox_value<xaml::Thickness>(originalMargin);
        auto margin = repeater.Margin();
        baselineMargin = margin;
        button = controls::Button();
        button.Name(L"NcerTaskbarEntry");
        button.Width(48);
        button.Padding({0, 0, 0, 0});
        // The default template uses separate theme brushes for hover and press.
        button.Background(xaml::Media::SolidColorBrush{winrt::Windows::UI::Colors::Transparent()});
        button.BorderThickness({0, 0, 0, 0});
        // Keep the screen's bottom-left pixel inside the button template's hit area.
        button.CornerRadius({0, 0, 0, 0});
        button.HorizontalAlignment(xaml::HorizontalAlignment::Left);
        button.VerticalAlignment(xaml::VerticalAlignment::Stretch);
        button.UseSystemFocusVisuals(true);
        controls::Image icon;
        icon.Width(24); icon.Height(24);
        xaml::Media::Imaging::BitmapImage bitmap{foundation::Uri(session->icon)};
        bitmap.DecodePixelWidth(48);
        icon.Source(bitmap);
        button.Content(icon);
        controls::ToolTipService::SetToolTip(button, winrt::box_value(L"打开 NcerLauncher"));
        xaml::Automation::AutomationProperties::SetName(button, L"打开 NcerLauncher");
        xaml::Automation::AutomationProperties::SetAutomationId(button, L"NcerTaskbarEntry");
        // Button handles pointer input internally. Listen to the press even when
        // handled so the release Click carries the original mouse-down time.
        pointerPressed = winrt::box_value(xaml::Input::PointerEventHandler([this](auto&&, xaml::Input::PointerRoutedEventArgs const& args) {
            auto kind = args.GetCurrentPoint(button).Properties().PointerUpdateKind();
            mousePressedAt = kind == winrt::Windows::UI::Input::PointerUpdateKind::LeftButtonPressed
                ? static_cast<LONG64>(static_cast<DWORD>(GetMessageTime())) + 1 : -1;
        }));
        pointerReleased = winrt::box_value(xaml::Input::PointerEventHandler([this](auto&&, auto&&) { mousePressedAt = -1; }));
        button.AddHandler(xaml::UIElement::PointerPressedEvent(), pointerPressed, true);
        button.AddHandler(xaml::UIElement::PointerReleasedEvent(), pointerReleased, true);
        button.AddHandler(xaml::UIElement::PointerCanceledEvent(), pointerReleased, true);
        click = button.Click([this, state = session](auto&&, auto&&) {
            if (state->Stopping()) return;
            AllowSetForegroundWindow(state->hostId);
            InterlockedExchange64(state->pressed, std::exchange(mousePressedAt, -1));
            SetEvent(state->toggle);
        });
        rightTap = button.RightTapped([state = session](auto&& sender, xaml::Input::RightTappedRoutedEventArgs const& args) {
            try {
                controls::MenuFlyout menu;
                for (auto const& item : std::vector<std::pair<wchar_t const*, HANDLE>>{{L"打开启动器", state->open}, {L"启动器设置", state->settings}, {L"关闭任务栏入口", state->disable}}) {
                    controls::MenuFlyoutItem action;
                    action.Text(item.first);
                    action.Click([state, signal = item.second](auto&&, auto&&) { if (!state->Stopping()) { AllowSetForegroundWindow(state->hostId); SetEvent(signal); } });
                    menu.Items().Append(action);
                }
                menu.ShowAt(sender.template as<xaml::FrameworkElement>());
                args.Handled(true);
            } catch (...) { state->Fail(); }
        });
        grid.Children().Append(button);
        // Symmetric reservation keeps the centered cluster centered; left-aligned
        // buttons and Widgets move into the reduced content area. The tray is a sibling.
        margin.Left += 48; margin.Right += 48;
        changedMargin = true;
        repeater.Margin(margin);
        grid.UpdateLayout();
        if (button.ActualWidth() < 47 || button.ActualHeight() < 20) throw winrt::hresult_error(E_FAIL);
        SetEvent(session->ready);
        if (!session->validationDirectory.empty()) Validate();
    }
    void Poll() noexcept {
        try {
            if (session->Stopping() || !IsWindow(taskbar) || !candidate.get()) {
                Restore();
                if (timer) { timer.Stop(); timer.Tick(tick); timer = nullptr; }
                if (--session->views == 0 && session->Stopping()) SetEvent(session->removed);
                return;
            }
            auto target = candidate.get();
            if (!IsPrimaryBottomTaskbar(taskbar) || !target.IsLoaded()) { if (button) Restore(); return; }
            if (!button) Insert(target);
        } catch (...) {
            session->ReportFailure("TaskbarView", winrt::to_hresult());
            session->Fail();
            try { Restore(); } catch (...) { }
        }
    }
    void Start() {
        timer = xaml::DispatcherTimer();
        timer.Interval(std::chrono::milliseconds(250));
        tick = timer.Tick([self = shared_from_this()](auto&&, auto&&) { self->Poll(); });
        timer.Start();
        Poll();
    }
};

struct Watcher : winrt::implements<Watcher, IVisualTreeServiceCallback2> {
    winrt::com_ptr<IXamlDiagnostics> diagnostics;
    std::shared_ptr<Session> session;
    std::map<InstanceHandle, HWND> roots;
    std::recursive_mutex rootsLock;
    foundation::IInspectable Get(InstanceHandle handle) {
        foundation::IInspectable value{nullptr};
        winrt::check_hresult(diagnostics->GetIInspectableFromHandle(handle, reinterpret_cast<::IInspectable**>(winrt::put_abi(value))));
        return value;
    }
    HRESULT STDMETHODCALLTYPE OnVisualTreeChange(ParentChildRelation relation, VisualElement element, VisualMutationType mutation) noexcept override {
        try {
            std::lock_guard guard(rootsLock);
            if (mutation == Remove) { roots.erase(element.Handle); return S_OK; }
            if (session->Stopping()) return S_OK;
            std::wstring type = element.Type ? element.Type : L"";
            if (type == L"Windows.UI.Xaml.Hosting.DesktopWindowXamlSource") {
                auto source = Get(element.Handle).try_as<IDesktopWindowXamlSourceNative>();
                HWND island{};
                if (source && SUCCEEDED(source->get_WindowHandle(&island))) {
                    HWND root = GetAncestor(island, GA_ROOT);
                    wchar_t name[128]{}; GetClassNameW(root, name, 128);
                    if (std::wstring(name) == L"Shell_TrayWnd") roots[element.Handle] = root;
                }
                return S_OK;
            }
            auto parent = roots.find(relation.Parent);
            if (parent == roots.end()) return S_OK;
            roots[element.Handle] = parent->second;
            if (type != L"Windows.UI.Xaml.Controls.Grid" || !element.Name || std::wstring(element.Name) != L"RootGrid") return S_OK;
            if (winrt::get_class_name(Get(relation.Parent)) != L"Taskbar.TaskbarFrame") return S_OK;
            auto target = Get(element.Handle).as<controls::Grid>();
            auto view = std::make_shared<EntryView>();
            view->session = session; view->taskbar = parent->second; view->candidate = winrt::make_weak(target);
            ++session->views;
            try {
                target.Dispatcher().RunAsync(winrt::Windows::UI::Core::CoreDispatcherPriority::Normal, [view] {
                    try { view->Start(); }
                    catch (...) { view->session->Fail(); if (--view->session->views == 0) SetEvent(view->session->removed); }
                });
            } catch (...) { --session->views; throw; }
        } catch (...) { session->ReportFailure("VisualTreeCallback", winrt::to_hresult()); session->Fail(); }
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE OnElementStateChanged(InstanceHandle, VisualElementState, LPCWSTR) noexcept override { return S_OK; }
};

struct Tap : winrt::implements<Tap, IObjectWithSite> {
    winrt::com_ptr<IUnknown> site;
    HRESULT STDMETHODCALLTYPE SetSite(IUnknown* value) noexcept override {
        std::shared_ptr<Session> session;
        try {
            site.copy_from(value);
            if (!value) return S_OK;
            auto diagnostics = site.as<IXamlDiagnostics>();
            BSTR data = nullptr;
            winrt::check_hresult(diagnostics->GetInitializationData(&data));
            auto config = Split(data ? data : L""); SysFreeString(data);
            if (config.size() != 3) return E_INVALIDARG;
            session = std::make_shared<Session>();
            session->hostId = std::stoul(config[0]); session->icon = config[1];
            session->validationDirectory = config[2];
            auto event = [&](wchar_t const* name, DWORD access) {
                HANDLE handle = OpenEventW(access, FALSE, EventName(session->hostId, name).c_str());
                if (!handle) throw winrt::hresult_error(HRESULT_FROM_WIN32(GetLastError()));
                return handle;
            };
            session->stop = event(L"stop", SYNCHRONIZE);
            session->ready = event(L"ready", EVENT_MODIFY_STATE);
            session->removed = event(L"removed", EVENT_MODIFY_STATE);
            session->fault = event(L"fault", EVENT_MODIFY_STATE);
            session->open = event(L"open", EVENT_MODIFY_STATE);
            session->toggle = event(L"toggle", EVENT_MODIFY_STATE);
            HANDLE timestamp = OpenFileMappingW(FILE_MAP_WRITE, FALSE, EventName(session->hostId, L"timestamp").c_str());
            if (!timestamp) winrt::throw_last_error();
            session->pressed = static_cast<LONG64*>(MapViewOfFile(timestamp, FILE_MAP_WRITE, 0, 0, sizeof(LONG64)));
            CloseHandle(timestamp);
            if (!session->pressed) throw winrt::hresult_error(E_FAIL);
            session->settings = event(L"settings", EVENT_MODIFY_STATE);
            session->disable = event(L"disable", EVENT_MODIFY_STATE);
            session->hostProcess = OpenProcess(SYNCHRONIZE, FALSE, session->hostId);
            if (!session->hostProcess) return HRESULT_FROM_WIN32(GetLastError());
            auto service = site.as<IVisualTreeService3>();
            std::thread([session, diagnostics, service] {
                try {
                    winrt::init_apartment(winrt::apartment_type::multi_threaded);
                    {
                        auto watcher = winrt::make_self<Watcher>(); watcher->diagnostics = diagnostics; watcher->session = session;
                        winrt::check_hresult(service->AdviseVisualTreeChange(watcher.get()));
                        HANDLE stopHandles[]{session->stop, session->hostProcess};
                        WaitForMultipleObjects(2, stopHandles, FALSE, INFINITE);
                        session->stopping = true;
                        service->UnadviseVisualTreeChange(watcher.get());
                        if (session->views == 0) SetEvent(session->removed);
                    }
                    winrt::uninit_apartment();
                } catch (...) { session->ReportFailure("VisualTreeSubscription", winrt::to_hresult()); session->Fail(); }
            }).detach();
            return S_OK;
        } catch (...) {
            auto code = winrt::to_hresult();
            if (session) session->ReportFailure("SetSite", code);
            return code;
        }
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
    if (clsid != TaskbarEntryClsid) return CLASS_E_CLASSNOTAVAILABLE;
    try { return winrt::make<Factory>().as(iid, result); } catch (...) { return winrt::to_hresult(); }
}
STDAPI DllCanUnloadNow() { return S_FALSE; }
