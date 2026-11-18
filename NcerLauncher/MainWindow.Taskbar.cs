using NcerLauncher.Core;
using NcerLauncher.Services;

namespace NcerLauncher;

public sealed partial class MainWindow
{
    private ActivationServer? activationServer;
    private TaskbarEntryService? taskbarEntry;
    private bool primaryMonitor;
    internal string TaskbarEntryStatus => taskbarEntry?.Status ?? "未启用";
    internal event Action? TaskbarEntryChanged;

    private void InitializeTaskbarEntry()
    {
        activationServer = new(request => DispatcherQueue.TryEnqueue(() => HandleActivation(request)));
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
    internal void HandleActivation(ActivationRequest request)
    {
        if (exiting) return;
        switch (request)
        {
            case ActivationRequest.Settings: OpenSettings(); break;
            case ActivationRequest.DisableTaskbar: SetTaskbarEntryEnabled(false); break;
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
