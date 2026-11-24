using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using NcerLauncher.Core;

namespace NcerLauncher;

public sealed partial class SettingsWindow
{
    private void AddLanguageSettings()
    {
        string[] values = [UiLanguage.System, UiLanguage.Chinese, UiLanguage.English];
        var picker = new ComboBox
        {
            Header = T("UiLanguage"),
            ItemsSource = new[] { T("WindowsLanguage"), "简体中文", "English" },
            SelectedIndex = Array.IndexOf(values, owner.VM.State.UiLanguage),
            MinWidth = 220
        };
        AutomationProperties.SetAutomationId(picker, "Settings.UiLanguage");
        var restart = new TextBlock { Text = T("RestartForLanguage"), TextWrapping = TextWrapping.Wrap, Opacity = .7 };
        void UpdateRestart() => restart.Visibility =
            owner.VM.State.UiLanguage == Localization.AppStrings.StartupPreference ? Visibility.Collapsed : Visibility.Visible;
        UpdateRestart();
        picker.SelectionChanged += (_, _) =>
        {
            if (picker.SelectedIndex < 0) return;
            var old = owner.VM.State.UiLanguage;
            var selected = values[picker.SelectedIndex];
            if (old == selected) return;
            if (!owner.VM.SaveLanguage(selected))
            {
                notice.Text = owner.VM.Status;
                picker.SelectedIndex = Array.IndexOf(values, old);
            }
            else notice.Text = "";
            UpdateRestart();
        };
        body.Children.Add(picker);
        body.Children.Add(restart);
    }
}
