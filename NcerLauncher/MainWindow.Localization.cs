using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace NcerLauncher;

public sealed partial class MainWindow
{
    private void ApplyLocalizedText()
    {
        Root.Language = Localization.AppStrings.Language;
        SearchBox.PlaceholderText = T("SearchApps");
        NoAppsText.Text = T("NoAppsFound");
        EmptyAddButton.Content = T("AddApp");
        ToolTipService.SetToolTip(SettingsButton, T("QuickSettings"));
        AutomationProperties.SetName(SearchBox, T("SearchApps"));
        AutomationProperties.SetName(SettingsButton, T("QuickSettings"));
        AutomationProperties.SetName(FolderTitleDisplay, T("RenameFolder"));
        AutomationProperties.SetName(FolderTitle, T("EditFolderName"));
        AutomationProperties.SetName(FolderCloseButton, T("CloseFolder"));
    }
}
