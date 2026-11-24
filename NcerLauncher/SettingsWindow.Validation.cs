using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Windowing;

namespace NcerLauncher;

public sealed partial class SettingsWindow
{
    internal async Task<Dictionary<string, bool>> VerifyContentAlignmentAsync()
    {
        var results = new Dictionary<string, bool>();
        var ready = new TaskCompletionSource();
        navigation.Loaded += (_, _) => ready.TrySetResult();
        Activate(); await ready.Task.WaitAsync(TimeSpan.FromSeconds(5));
        async Task Check(string name, bool open, bool capture)
        {
            navigation.IsPaneOpen = open;
            navigation.UpdateLayout();
            // Allow NavigationView's own pane transition to settle before measuring.
            await Task.Delay(400); navigation.UpdateLayout();
            var viewport = (Microsoft.UI.Xaml.Controls.ScrollViewer)navigation.Content;
            var point = body.TransformToVisual(viewport).TransformPoint(new Windows.Foundation.Point());
            results[name] = Math.Abs(point.X - 32) < 2 && body.ActualWidth <= 720.5;
            if (capture) await owner.SaveUiSnapshotAsync(name + "-0.3.0", navigation);
        }
        try
        {
            await Check("SettingsNormalPaneOpen", true, false);
            await Check("SettingsNormalPaneCollapsed", false, false);
            if (AppWindow.Presenter is OverlappedPresenter presenter) presenter.Maximize();
            await Check("SettingsMaximizedPaneOpen", true, true);
            await Check("SettingsMaximizedPaneCollapsed", false, true);
            navigation.SelectedItem = navigation.MenuItems[1];
            await Check("AppearancePageLeftAligned", false, false);
            results["AppearanceIncludesNameFontSize"] = body.Children.OfType<Microsoft.UI.Xaml.Controls.Slider>().Any(s => (string?)s.Header == T("AppFolderNameSize") && s.Value == owner.VM.State.NameFontSize);
            navigation.SelectedItem = navigation.MenuItems[2];
            await Check("AppManagementPageLeftAligned", true, false);
            await owner.SaveUiSnapshotAsync("sorting-settings-0.3.0", navigation);
            navigation.SelectedItem = navigation.FooterMenuItems[0];
            await Check("AboutPageLeftAligned", true, false);
            var version = typeof(App).Assembly.GetName().Version;
            results["AboutShowsAppVersionAndDataLocation"] = body.Children.OfType<Microsoft.UI.Xaml.Controls.TextBlock>().Any(t => t.Text == TF("Version", version?.ToString(3) ?? T("Unknown")))
                && body.Children.OfType<Microsoft.UI.Xaml.Controls.TextBlock>().Any(t => t.Text == Core.StateStore.DataDirectory);
            foreach (var theme in new[] { ElementTheme.Light, ElementTheme.Dark })
            {
                navigation.RequestedTheme = body.RequestedTheme = theme;
                navigation.UpdateLayout(); await Task.Delay(100);
                await owner.SaveUiSnapshotAsync("about-" + theme.ToString().ToLowerInvariant(), navigation);
            }
        }
        finally { Close(); }
        return results;
    }
}

