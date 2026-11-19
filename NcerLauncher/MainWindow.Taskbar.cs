using NcerLauncher.Core;
using NcerLauncher.Services;

namespace NcerLauncher;

public sealed partial class MainWindow
{
    private ActivationServer? activationServer;
    private TaskbarEntryService? taskbarEntry;
    private bool primaryMonitor;
    private (uint Opened, uint Closed)? lastVisibleInterval;
    private uint openedAt;
    internal string TaskbarEntryStatus => taskbarEntry?.Status ?? "未启用";
    internal event Action? TaskbarEntryChanged;

    private void InitializeTaskbarEntry()
    {
        activationServer = new((request, pressed) => DispatcherQueue.TryEnqueue(() => HandleActivation(request, pressed)));
        taskbarEntry = new(action => DispatcherQueue.TryEnqueue(() => action()));
        taskbarEntry.Changed += () => TaskbarEntryChanged?.Invoke();
        taskbarEntry.DisabledByButton += () => SetTaskbarEntryEnabled(false);
        if (VM.State.TaskbarEntryEnabled && InteractionDataDirectory is null) _ = taskbarEntry.SetEnabledAsync(true);
    }
    internal async void SetTaskbarEntryEnabled(bool enabled)
    {
        VM.State.TaskbarEntryEnabled = enabled;
        VM.Save();
        if (taskbarEntry is not null) await taskbarEntry.SetEnabledAsync(enabled);
    }
    internal void HandleActivation(ActivationRequest request, uint? pressed = null)
    {
        if (exiting) return;
        switch (request)
        {
            case ActivationRequest.Settings: OpenSettings(); break;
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
