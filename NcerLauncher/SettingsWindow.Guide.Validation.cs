using Microsoft.UI.Xaml.Controls;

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
            SelectPage("应用管理");
            checks["HiddenListIncludesFolderAndApp"] = body.Children.OfType<Grid>().SelectMany(g => g.Children.OfType<TextBlock>())
                .Any(t => t.Text == "文件夹 · " + owner.VM.Name(folder)) && body.Children.OfType<Grid>().SelectMany(g => g.Children.OfType<TextBlock>()).Any(t => t.Text == "应用 · " + owner.VM.Name(member));
            owner.VM.SetHidden(folder, false);
            checks["RestoreFolderKeepsAppHidden"] = owner.VM.VisibleOrder.Contains(folder) && owner.VM.State.Hidden.Contains(member);
            checks["RestoreRefreshesSettingsList"] = !body.Children.OfType<Grid>().SelectMany(g => g.Children.OfType<TextBlock>()).Any(t => t.Text == "文件夹 · " + owner.VM.Name(folder));
            SelectPage("使用指南");
            checks["GuidePageHasPreferenceAndReset"] = body.Children.OfType<ToggleSwitch>().Any(t => (string)t.Header == "显示使用提示") && body.Children.OfType<Button>().Any(b => (string)b.Content == "重新显示提示");
            checks["GuidePageContainsAllTopics"] = Core.GuidanceService.Topics.All(topic => body.Children.OfType<TextBlock>().Any(t => t.Text == topic.Title));
            navigation.UpdateLayout();
            await Task.Delay(300);
            await owner.SaveUiSnapshotAsync("guidance-page", navigation);
            SelectPage("常规");
            checks["GuideSettingsTargetSelectsGeneral"] = body.Children.OfType<ToggleSwitch>().Any(t => (string)t.Header == "登录 Windows 时启动");
            SelectPage("外观");
            bool originalBlur = owner.VM.State.BlurWallpaper;
            try
            {
                var mode = body.Children.OfType<ComboBox>().Single(c => (string?)c.Header == "背景显示");
                mode.SelectedIndex = 1;
                checks["AppearanceSelectsSharpWallpaper"] = !owner.VM.State.BlurWallpaper;
                mode.SelectedIndex = 0;
                checks["AppearanceSelectsBlurredWallpaper"] = owner.VM.State.BlurWallpaper;
            }
            finally { owner.SetBlurWallpaper(originalBlur); }
        }
        finally { Close(); }
        return checks;
    }
}
