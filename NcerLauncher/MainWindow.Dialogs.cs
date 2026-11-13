using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using NcerLauncher.Core;

namespace NcerLauncher;

public sealed partial class MainWindow
{
    private Brush CreatePopupBackground(bool light, bool opaque)
    {
        if (accessibility.HighContrast) return (Brush)Application.Current.Resources["SolidBackgroundFillColorBaseBrush"];
        byte neutral = light ? (byte)243 : (byte)32;
        var color = Windows.UI.Color.FromArgb(255, neutral, neutral, neutral);
        return opaque ? new SolidColorBrush(color)
            : new AcrylicBrush { TintColor = color, TintOpacity = .08, TintLuminosityOpacity = .12, FallbackColor = color };
    }

    private void StyleMenu(MenuFlyout menu)
    {
        menu.Opening += (_, _) =>
        {
            var style = new Style(typeof(MenuFlyoutPresenter));
            style.Setters.Add(new Setter(Control.BackgroundProperty, CreatePopupBackground(Root.ActualTheme == ElementTheme.Light, !ui.AdvancedEffectsEnabled)));
            style.Setters.Add(new Setter(Control.CornerRadiusProperty, new CornerRadius(14)));
            style.Setters.Add(new Setter(FrameworkElement.RequestedThemeProperty, Root.ActualTheme));
            menu.MenuFlyoutPresenterStyle = style;
        };
        menu.Opened += (_, _) => ++openMenuCount;
        menu.Closed += (_, _) => openMenuCount = Math.Max(0, openMenuCount - 1);
    }

    private ContentDialog CreateLauncherDialog(string title, object content, string primaryText)
    {
        double width = Math.Min(520, Math.Max(296, Root.ActualWidth - 48));
        var dialog = new ContentDialog
        {
            Title = new TextBlock { Text = title, FontSize = 23, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Width = width - 56 },
            Content = content, PrimaryButtonText = primaryText, CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary, XamlRoot = Root.XamlRoot, RequestedTheme = Root.ActualTheme,
            Background = CreatePopupBackground(Root.ActualTheme == ElementTheme.Light, !ui.AdvancedEffectsEnabled),
            CornerRadius = new CornerRadius(28), BorderThickness = new Thickness(accessibility.HighContrast ? 2 : 0)
        };
        dialog.Resources["OverlayCornerRadius"] = new CornerRadius(28);
        dialog.Resources["ContentDialogPadding"] = new Thickness(28);
        dialog.Resources["ContentDialogMaxWidth"] = 640d;
        dialog.Resources["ContentDialogMinWidth"] = width;
        dialog.Resources["ContentDialogTopOverlay"] = new SolidColorBrush(Colors.Transparent);
        dialog.Resources["ContentDialogSeparatorThickness"] = new Thickness(0);
        dialog.Resources["ContentDialogSmokeFill"] = new SolidColorBrush(Windows.UI.Color.FromArgb(101, 0, 0, 0));
        return dialog;
    }

    private async Task<ContentDialogResult> ShowLauncherDialogAsync(ContentDialog dialog)
    {
        if (activeDialog is not null || filePickerOpen) return ContentDialogResult.None;
        activeDialog = dialog;
        try { return await dialog.ShowAsync(); }
        catch (Exception ex) { VM.Report("无法打开弹窗：" + ex.Message); return ContentDialogResult.None; }
        finally { activeDialog = null; }
    }

    public sealed record FolderDestination(string Id, string Name);
    private sealed class DestinationPicker(ContentDialog dialog, ListView list, Button back)
    {
        public ContentDialog Dialog { get; } = dialog;
        public ListView List { get; } = list;
        public Button Back { get; } = back;
        public string? Destination { get; set; }
    }

    private DestinationPicker CreateDestinationPicker(string id, LayoutService layout, string name)
    {
        var path = new TextBlock { TextWrapping = TextWrapping.Wrap, Opacity = .7 };
        var empty = new TextBlock { Text = "此处没有可进入的文件夹，可直接移到这里。", TextWrapping = TextWrapping.Wrap, Opacity = .65,
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, Margin = new Thickness(16), IsHitTestVisible = false };
        var list = new ListView { Height = 280, SelectionMode = ListViewSelectionMode.None, IsItemClickEnabled = true };
        list.ItemTemplate = (DataTemplate)XamlReader.Load("""
            <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
              <Grid ColumnSpacing="12" Padding="4,10"><Grid.ColumnDefinitions><ColumnDefinition Width="Auto"/><ColumnDefinition Width="*"/></Grid.ColumnDefinitions>
                <FontIcon Glyph="&#xE8B7;" FontSize="20"/>
                <TextBlock Grid.Column="1" Text="{Binding Name}" TextTrimming="CharacterEllipsis" VerticalAlignment="Center"/>
              </Grid>
            </DataTemplate>
            """);
        var back = new Button { Content = "返回上一级", HorizontalAlignment = HorizontalAlignment.Left, Style = (Style)Root.Resources["FolderQuietButtonStyle"] };
        var panel = new StackPanel { Spacing = 16, MinWidth = 240 };
        var listHost = new Grid(); listHost.Children.Add(list); listHost.Children.Add(empty);
        panel.Children.Add(path); panel.Children.Add(back); panel.Children.Add(listHost);
        var picker = new DestinationPicker(CreateLauncherDialog("移动“" + name + "”", panel, "移到这里"), list, back);
        void Refresh()
        {
            path.Text = picker.Destination is null ? "主界面" : "主界面 / " + string.Join(" / ", layout.Ancestors(picker.Destination).Append(layout.Folder(picker.Destination)!).Select(f => f.Name));
            back.IsEnabled = picker.Destination is not null;
            var folders = layout.Children(picker.Destination).Select(layout.Folder).OfType<FolderEntry>()
                .Where(f => layout.CanMove(id, f.Id)).Select(f => new FolderDestination(f.Id, f.Name)).ToArray();
            list.ItemsSource = folders;
            empty.Visibility = folders.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            picker.Dialog.IsPrimaryButtonEnabled = layout.CanMove(id, picker.Destination);
        }
        back.Click += (_, _) => { picker.Destination = picker.Destination is null ? null : layout.Parent(picker.Destination); Refresh(); };
        list.ItemClick += (_, e) =>
        {
            if (e.ClickedItem is not FolderDestination target || !layout.CanMove(id, target.Id)) return;
            // Let ListView finish dispatching the click before replacing its item collection.
            DispatcherQueue.TryEnqueue(() => { picker.Destination = target.Id; Refresh(); });
        };
        Refresh();
        return picker;
    }
}
