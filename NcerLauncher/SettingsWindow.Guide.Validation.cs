using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using NcerLauncher.Core;

namespace NcerLauncher;

public sealed partial class SettingsWindow
{
    internal async Task<Dictionary<string, bool>> VerifyGuideAndHiddenAsync(string folder, string member)
    {
        var checks = new Dictionary<string, bool>();
        var ready = new TaskCompletionSource();
        navigation.Loaded += (_, _) => ready.TrySetResult();
        Activate(); await ready.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try
        {
            checks["SettingsOpensWithLightThemeAppliedToWindowAndContent"] = navigation.RequestedTheme == ElementTheme.Light
                && navigation.ActualTheme == ElementTheme.Light && body.ActualTheme == ElementTheme.Light;
            SelectPage("ManageApps");
            checks["HiddenListIncludesFolderAndApp"] = body.Children.OfType<Grid>().SelectMany(g => g.Children.OfType<TextBlock>())
                .Any(t => t.Text == TF("FolderNameLabel", owner.VM.Name(folder))) && body.Children.OfType<Grid>().SelectMany(g => g.Children.OfType<TextBlock>()).Any(t => t.Text == TF("AppNameLabel", owner.VM.Name(member)));
            owner.VM.SetHidden(folder, false);
            checks["RestoreFolderKeepsAppHidden"] = owner.VM.VisibleOrder.Contains(folder) && owner.VM.State.Hidden.Contains(member);
            checks["RestoreRefreshesSettingsList"] = !body.Children.OfType<Grid>().SelectMany(g => g.Children.OfType<TextBlock>()).Any(t => t.Text == TF("FolderNameLabel", owner.VM.Name(folder)));
            SelectPage("Guide");
            checks["GuidePageHasPreferenceAndReset"] = body.Children.OfType<ToggleSwitch>().Any(t => (string)t.Header == T("ShowTips")) && body.Children.OfType<Button>().Any(b => (string)b.Content == T("ResetTips"));
            checks["GuidePageContainsAllTopics"] = Core.GuidanceService.Topics.All(topic => body.Children.OfType<TextBlock>().Any(t => t.Text == T(topic.TitleKey)));
            navigation.UpdateLayout();
            await Task.Delay(300);
            await owner.SaveUiSnapshotAsync("guidance-page", navigation);
            SelectPage("General");
            checks["GuideSettingsTargetSelectsGeneral"] = body.Children.OfType<ToggleSwitch>().Any(t => (string)t.Header == T("RunAtSignIn"));
            var languagePicker = body.Children.OfType<ComboBox>().Single(c =>
                Microsoft.UI.Xaml.Automation.AutomationProperties.GetAutomationId(c) == "Settings.UiLanguage");
            checks["LanguagePickerUsesSelectedLocale"] = (string)languagePicker.Header ==
                (Localization.AppStrings.Language == UiLanguage.Chinese ? "界面语言" : "Display language");
            var savedLanguage = owner.VM.State.UiLanguage;
            int savedIndex = languagePicker.SelectedIndex;
            languagePicker.SelectedIndex = Localization.AppStrings.Language == UiLanguage.Chinese ? 2 : 1;
            checks["SwitchingLanguagePersistsWithoutChangingCurrentUi"] =
                StateStore.ReadLanguagePreference(MainWindow.InteractionDataDirectory) == owner.VM.State.UiLanguage &&
                owner.VM.State.UiLanguage != savedLanguage &&
                (string)languagePicker.Header == T("UiLanguage") &&
                body.Children.OfType<TextBlock>().Any(text => text.Text == T("RestartForLanguage") && text.Visibility == Visibility.Visible);
            languagePicker.SelectedIndex = savedIndex;
            SelectPage("Appearance");
            var originalMode = owner.VM.State.BackgroundMode;
            int originalTintOpacity = owner.VM.State.TranslucentTintOpacity;
            var theme = body.Children.OfType<ComboBox>().Single(c => (string?)c.Header == T("Theme"));
            int originalTheme = theme.SelectedIndex;
            try
            {
                var mode = body.Children.OfType<ComboBox>().Single(c => (string?)c.Header == T("Background"));
                checks["AppearanceListsThreeBackgroundModes"] = mode.Items.Cast<string>().SequenceEqual(MainWindow.BackgroundOptions.Select(option => option.Label));
                mode.SelectedItem = T("Translucent");
                checks["AppearanceSelectsTranslucentBackground"] = owner.VM.State.BackgroundMode == BackgroundMode.Translucent;
                var backdrop = owner.SystemBackdrop;
                bool themeSwitchesPreserveBackdrop = true;
                foreach (var (index, expected) in new[] { (1, ElementTheme.Light), (2, ElementTheme.Dark), (0, ElementTheme.Default), (1, ElementTheme.Light) })
                {
                    theme.SelectedIndex = index;
                    await Task.Delay(50);
                    themeSwitchesPreserveBackdrop &= owner.Content is FrameworkElement root && root.RequestedTheme == expected
                        && navigation.RequestedTheme == expected && body.ActualTheme == navigation.ActualTheme
                        && owner.VM.State.BackgroundMode == BackgroundMode.Translucent && ReferenceEquals(owner.SystemBackdrop, backdrop);
                    if (backdrop is not null && owner.Content is FrameworkElement launcherRoot)
                        themeSwitchesPreserveBackdrop &= launcherRoot.FindName("Tint") is Border { Background: SolidColorBrush tint }
                            && tint.Color.A is > 0 and < 255
                            && (tint.Color.R > 127) == (launcherRoot.ActualTheme == ElementTheme.Light);
                }
                checks["AppearanceThemeSwitchesPreserveTranslucentBackdrop"] = themeSwitchesPreserveBackdrop;
                var tintSlider = tintOpacityChoice!;
                var launcherTint = (Border)((FrameworkElement)owner.Content).FindName("Tint");
                tintSlider.Value = 0;
                checks["TranslucencyTintCanBeCleared"] = tintSlider.IsEnabled && owner.VM.State.TranslucentTintOpacity == 0
                    && (backdrop is null || launcherTint.Background is SolidColorBrush { Color.A: 0 });
                tintSlider.Value = 100;
                checks["TranslucencyTintCanBeOpaque"] = owner.VM.State.TranslucentTintOpacity == 100
                    && (backdrop is null || launcherTint.Background is SolidColorBrush { Color.A: 255 });
                mode.SelectedIndex = 1;
                checks["AppearanceSelectsSharpWallpaper"] = owner.VM.State.BackgroundMode == BackgroundMode.SharpWallpaper;
                checks["WallpaperModeDisablesTranslucencyTintSetting"] = !tintSlider.IsEnabled;
                mode.SelectedIndex = 0;
                checks["AppearanceSelectsBlurredWallpaper"] = owner.VM.State.BackgroundMode == BackgroundMode.BlurredWallpaper;
                owner.SetBackgroundMode(BackgroundMode.Translucent);
                checks["AppearanceReflectsExternalBackgroundSelection"] = (string?)mode.SelectedItem == T("Translucent");
            }
            finally
            {
                theme.SelectedIndex = originalTheme;
                owner.SetBackgroundMode(originalMode);
                owner.SetTranslucentTintOpacity(originalTintOpacity);
            }
        }
        finally { Close(); }
        return checks;
    }
}
