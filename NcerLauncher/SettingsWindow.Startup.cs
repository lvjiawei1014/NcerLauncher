using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
#if MSIX
using Windows.ApplicationModel;
#else
using Microsoft.Win32;
#endif

namespace NcerLauncher;

public sealed partial class SettingsWindow
{
    private void AddStartupSettings()
    {
#if MSIX
        var startup = new ToggleSwitch { OnContent = T("On"), OffContent = T("Off"), Header = T("RunAtSignIn"), IsEnabled = false };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Opacity = .7 };
        bool updating = false;
        void ShowState(StartupTaskState state)
        {
            updating = true;
            startup.IsOn = state is StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy;
            startup.IsEnabled = state is StartupTaskState.Enabled or StartupTaskState.Disabled;
            status.Text = state switch
            {
                StartupTaskState.DisabledByUser => T("StartupDisabledByUser"),
                StartupTaskState.DisabledByPolicy or StartupTaskState.EnabledByPolicy => T("StartupManaged"),
                _ => ""
            };
            owner.VM.State.StartWithWindows = startup.IsOn;
            updating = false;
        }

        startup.Loaded += async (_, _) =>
        {
            try { ShowState((await StartupTask.GetAsync("NcerLauncherStartup")).State); }
            catch (Exception ex) { status.Text = TextError("ReadStartupFailed", ex); }
        };
        startup.Toggled += async (_, _) =>
        {
            if (updating || !startup.IsEnabled) return;
            bool enable = startup.IsOn;
            var previous = !enable;
            startup.IsEnabled = false;
            try
            {
                var task = await StartupTask.GetAsync("NcerLauncherStartup");
                if (!enable) task.Disable();
                ShowState(enable ? await task.RequestEnableAsync() : task.State);
            }
            catch (Exception ex)
            {
                updating = true;
                startup.IsOn = previous;
                startup.IsEnabled = true;
                status.Text = TextError("SetStartupFailed", ex);
                updating = false;
            }
        };
        body.Children.Add(startup);
        body.Children.Add(status);
#else
        var startup = new ToggleSwitch { OnContent = T("On"), OffContent = T("Off"), Header = T("RunAtSignIn"), IsOn = owner.VM.State.StartWithWindows };
        startup.Toggled += (_, _) =>
        {
            try
            {
                using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
                if (startup.IsOn) key.SetValue("NcerLauncher", "\"" + Environment.ProcessPath + "\" --background");
                else key.DeleteValue("NcerLauncher", false);
                owner.VM.State.StartWithWindows = startup.IsOn;
                owner.VM.Save();
            }
            catch (Exception ex) { notice.Text = TextError("SetStartupFailed", ex); }
        };
        body.Children.Add(startup);
#endif
    }
}
