using NcerLauncher.Core;
using NcerLauncher.Services;

namespace NcerLauncher;

public sealed partial class MainWindow
{
    private ActivationServer? activationServer;
    private bool primaryMonitor;
#if !MSIX
    private TaskbarEntryService? taskbarEntry;
    private (uint Opened, uint Closed)? lastVisibleInterval;
    private uint openedAt;
    internal string TaskbarEntryStatus => taskbarEntry?.Status ?? T("TaskbarDisabled");
    internal event Action? TaskbarEntryChanged;

    private void InitializeTaskbarEntry()
    {
        taskbarEntry = new(action => DispatcherQueue.TryEnqueue(() => action()));
        taskbarEntry.Changed += () => TaskbarEntryChanged?.Invoke();
        taskbarEntry.DisabledByButton += () => SetTaskbarEntryEnabled(false);
        if (VM.State.TaskbarEntryEnabled && InteractionDataDirectory is null) _ = taskbarEntry.SetEnabledAsync(true);
    }
#endif
    private void InitializeActivation()
    {
        activationServer = new((request, pressed) => DispatcherQueue.TryEnqueue(() => HandleActivation(request, pressed)));
#if !MSIX
        InitializeTaskbarEntry();
#endif
    }

#if !MSIX
    internal async void SetTaskbarEntryEnabled(bool enabled)
    {
        VM.State.TaskbarEntryEnabled = enabled;
        VM.Save();
        if (taskbarEntry is not null) await taskbarEntry.SetEnabledAsync(enabled);
    }
#endif
    internal void HandleActivation(ActivationRequest request, uint? pressed = null)
    {
        if (exiting) return;
        switch (request)
        {
            case ActivationRequest.Settings: OpenSettings(); break;
#if !MSIX
            case ActivationRequest.DisableTaskbar: SetTaskbarEntryEnabled(false); break;
            case ActivationRequest.ToggleTaskbar:
                if (transition.State is LauncherVisibility.Visible or LauncherVisibility.Opening || initializing)
                    HideLauncher();
                // An outside click can hide us on mouse-down, before the taskbar sends Click on release.
                else if (pressed is not uint time || lastVisibleInterval is not { } interval ||
                    unchecked(time - interval.Opened) > unchecked(interval.Closed - interval.Opened))
                {
                    primaryMonitor = true;
                    ShowLauncherCore();
                }
                break;
#else
            case ActivationRequest.DisableTaskbar:
            case ActivationRequest.ToggleTaskbar:
                break;
#endif
            case ActivationRequest.OpenPrimary:
                primaryMonitor = true;
                if (transition.State is LauncherVisibility.Visible or LauncherVisibility.Opening)
                {
                    PositionWindow(); Activate(); Native.SetForegroundWindow(hwnd);
                    SearchBox.Focus(Microsoft.UI.Xaml.FocusState.Programmatic);
                }
                else ShowLauncherCore();
                break;
            default: ShowLauncher(); break;
        }
    }
}
