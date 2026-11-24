using System.Text.Json;
using Microsoft.UI.Xaml;
using NcerLauncher.Core;
using NcerLauncher.Services;

namespace NcerLauncher;
public sealed partial class MainWindow
{
    private async Task RunTaskbarValidationAsync()
    {
        if (InteractionDataDirectory is not { } directory || !Environment.GetCommandLineArgs().Contains("--validate-taskbar")) return;
        var checks = new Dictionary<string, bool>();
        await File.WriteAllTextAsync(Path.Combine(directory, "taskbar-progress.txt"), "Started");
        try
        {
            await Task.Delay(1500);
            HideLauncher();
            await Task.Delay(300);
            bool originalMode = WindowedMode;
            foreach (bool windowed in new[] { false, true })
            {
                SetWindowedMode(windowed);
                string mode = windowed ? "Windowed" : "Fullscreen";
                HandleActivation(ActivationRequest.ToggleTaskbar);
                await transition.Completion;
                checks[mode + "ToggleOpens"] = transition.State == LauncherVisibility.Visible;

                uint mouseDown = unchecked((uint)Environment.TickCount);
                HideLauncher(); // Simulate outside-click dismissal before the button releases.
                await transition.Completion;
                HandleActivation(ActivationRequest.ToggleTaskbar, mouseDown);
                checks[mode + "DismissedClickDoesNotReopen"] = transition.State == LauncherVisibility.Hidden;

                HandleActivation(ActivationRequest.ToggleTaskbar);
                HandleActivation(ActivationRequest.ToggleTaskbar);
                await transition.Completion;
                checks[mode + "SecondToggleCloses"] = transition.State == LauncherVisibility.Hidden;
            }
            SetWindowedMode(originalMode);
            await taskbarEntry!.SetEnabledAsync(true);
            await File.AppendAllTextAsync(Path.Combine(directory, "taskbar-progress.txt"), "\n" + TaskbarEntryStatus);
            for (int i = 0; i < 80 && !File.Exists(Path.Combine(directory, "native-enabled.json")) && taskbarEntry!.StatusKey is not ("TaskbarFailed" or "TaskbarExited" or "TaskbarRetry") && taskbarEntry!.StatusKey != "TaskbarIncompatible"; ++i) await Task.Delay(250);
            checks["NativeEntryEnabled"] = taskbarEntry!.StatusKey == "TaskbarEnabled";
            for (int i = 0; i < 20 && transition.State != LauncherVisibility.Visible; ++i) await Task.Delay(250);
            checks["NativeButtonOpensLauncher"] = transition.State == LauncherVisibility.Visible;
            checks["SearchFocused"] = ReferenceEquals(Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(Root.XamlRoot), SearchBox);
            var monitor = Native.MonitorFromPoint(default, 1);
            var info = new Native.MONITORINFO { Size = (uint)System.Runtime.InteropServices.Marshal.SizeOf<Native.MONITORINFO>() };
            Native.GetMonitorInfo(monitor, ref info);
            checks["PrimaryMonitor"] = AppWindow.Position.X == info.Monitor.Left && AppWindow.Position.Y == info.Monitor.Top;
            if (File.Exists(Path.Combine(directory, "native-enabled.json")))
            {
                using var native = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(directory, "native-enabled.json")));
                checks["NativeLayoutReservesSpace"] = native.RootElement.GetProperty("buttonWidth").GetDouble() == 48 && native.RootElement.GetProperty("leftmostExistingItem").GetDouble() >= 48;
            }
            await taskbarEntry.SetEnabledAsync(false);
            checks["Disabled"] = TaskbarEntryStatus == T("TaskbarDisabled");
            if (File.Exists(Path.Combine(directory, "native-restored.json")))
            {
                using var restored = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(directory, "native-restored.json")));
                checks["NativeLayoutRestored"] = restored.RootElement.GetProperty("marginRestored").GetBoolean();
            }
            await taskbarEntry.SetEnabledAsync(true);
            for (int i = 0; i < 60 && taskbarEntry!.StatusKey != "TaskbarEnabled" && taskbarEntry!.StatusKey is not ("TaskbarFailed" or "TaskbarExited" or "TaskbarRetry") && taskbarEntry!.StatusKey != "TaskbarIncompatible"; ++i) await Task.Delay(250);
            checks["ReenabledWithoutExplorerRestart"] = taskbarEntry!.StatusKey == "TaskbarEnabled";
            var disabling = taskbarEntry.SetEnabledAsync(false);
            var enabling = taskbarEntry.SetEnabledAsync(true);
            await Task.WhenAll(disabling, enabling);
            for (int i = 0; i < 60 && taskbarEntry!.StatusKey != "TaskbarEnabled" && taskbarEntry!.StatusKey is not ("TaskbarFailed" or "TaskbarExited" or "TaskbarRetry"); ++i) await Task.Delay(250);
            checks["RapidToggleEndsEnabled"] = taskbarEntry!.StatusKey == "TaskbarEnabled";
            // Exercise recovery when the external manager disappears without sending stop.
            string recoveryReport = Path.Combine(directory, "native-restored.json");
            File.Delete(recoveryReport);
            taskbarEntry.TerminateHostForValidation();
            for (int i = 0; i < 20 && !File.Exists(recoveryReport); ++i) await Task.Delay(250);
            checks["ManagerExitRemovesEntry"] = File.Exists(recoveryReport);
            if (File.Exists(recoveryReport))
            {
                using var recovery = JsonDocument.Parse(await File.ReadAllTextAsync(recoveryReport));
                checks["ManagerExitRestoresLayout"] = recovery.RootElement.GetProperty("marginRestored").GetBoolean();
            }
        }
        catch (Exception ex) { await File.WriteAllTextAsync(Path.Combine(directory, "taskbar-error.txt"), ex.ToString()); checks["NoException"] = false; }
        finally
        {
            await taskbarEntry!.SetEnabledAsync(false);
            await File.WriteAllTextAsync(Path.Combine(directory, "taskbar-validation.json"), JsonSerializer.Serialize(new { checks, Status = TaskbarEntryStatus }, new JsonSerializerOptions { WriteIndented = true }));
            ExitApp();
        }
    }
}
