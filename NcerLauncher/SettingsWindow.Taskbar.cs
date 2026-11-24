using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace NcerLauncher;

public sealed partial class SettingsWindow
{
    private ToggleSwitch? taskbarToggle;
    private TextBlock? taskbarStatus;
    private bool updatingTaskbar;
    private void AddTaskbarEntrySettings()
    {
        taskbarToggle = new ToggleSwitch { OnContent = T("On"), OffContent = T("Off"), Header = T("TaskbarEntry"), IsOn = owner.VM.State.TaskbarEntryEnabled };
        taskbarStatus = new TextBlock { Text = owner.TaskbarEntryStatus, TextWrapping = TextWrapping.Wrap, Opacity = .7 };
        taskbarToggle.Toggled += (_, _) => { if (!updatingTaskbar) owner.SetTaskbarEntryEnabled(taskbarToggle.IsOn); };
        var group = new StackPanel { Spacing = 8 };
        group.Children.Add(taskbarToggle);
        group.Children.Add(new TextBlock { Text = T("TaskbarEntryHelp"), TextWrapping = TextWrapping.Wrap, Opacity = .7 });
        group.Children.Add(taskbarStatus);
        body.Children.Add(group);
    }
    private void UpdateTaskbarEntry()
    {
        updatingTaskbar = true;
        if (taskbarToggle is not null) taskbarToggle.IsOn = owner.VM.State.TaskbarEntryEnabled;
        if (taskbarStatus is not null) taskbarStatus.Text = owner.TaskbarEntryStatus;
        updatingTaskbar = false;
    }
}
