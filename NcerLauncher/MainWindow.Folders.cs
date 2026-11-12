using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace NcerLauncher;

public sealed partial class MainWindow
{
    private bool editingFolderTitle;
    private int folderAnimationGeneration;
    private int folderPopupAnimationCount;
    private TaskCompletionSource<bool> folderOpenCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static T? FindPart<T>(DependencyObject root, string name) where T : FrameworkElement
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T part && part.Name == name) return part;
            if (FindPart<T>(child, name) is { } nested) return nested;
        }
        return null;
    }
    private void CenterSearchContent()
    {
        if (FindPart<ScrollViewer>(SearchBox, "ContentElement") is { } content) content.VerticalAlignment = VerticalAlignment.Center;
        if (FindPart<TextBlock>(SearchBox, "PlaceholderTextContentPresenter") is { } placeholder) placeholder.VerticalAlignment = VerticalAlignment.Center;
    }
    private void ApplyInputAndFolderAppearance(bool light, bool opaque)
    {
        Brush background = accessibility.HighContrast ? (Brush)Application.Current.Resources["TextControlBackground"] : new SolidColorBrush(Windows.UI.Color.FromArgb(48, light ? (byte)255 : (byte)18, light ? (byte)255 : (byte)22, light ? (byte)255 : (byte)30));
        Brush border = accessibility.HighContrast ? (Brush)Application.Current.Resources["SystemControlForegroundBaseHighBrush"] : new SolidColorBrush(Windows.UI.Color.FromArgb(65, 255, 255, 255));
        Brush focused = accessibility.HighContrast ? (Brush)Application.Current.Resources["SystemControlHighlightAccentBrush"] : new SolidColorBrush(Windows.UI.Color.FromArgb(125, 255, 255, 255));
        foreach (string key in new[] { "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused" }) SearchBox.Resources[key] = background;
        SearchBox.Resources["TextControlBorderBrush"] = border;
        SearchBox.Resources["TextControlBorderBrushPointerOver"] = border;
        SearchBox.Resources["TextControlBorderBrushFocused"] = focused;
        SearchBox.Resources["TextControlBorderThemeThicknessFocused"] = new Thickness(1);
        SearchBox.Background = background; SearchBox.BorderBrush = border; SearchBox.BorderThickness = new Thickness(1);
        byte neutral = light ? (byte)243 : (byte)32;
        var themeColor = Windows.UI.Color.FromArgb(255, neutral, neutral, neutral);
        FolderPanel.Background = accessibility.HighContrast ? (Brush)Application.Current.Resources["SolidBackgroundFillColorBaseBrush"] : new SolidColorBrush(Windows.UI.Color.FromArgb(opaque ? (byte)255 : (byte)235, themeColor.R, themeColor.G, themeColor.B));
        foreach (var button in new[] { FolderBackButton, FolderCloseButton })
        {
            if (accessibility.HighContrast) { button.Resources.Remove("ButtonBackgroundPointerOver"); button.Resources.Remove("ButtonBackgroundPressed"); continue; }
            button.Resources["ButtonBackgroundPointerOver"] = new SolidColorBrush(Windows.UI.Color.FromArgb(28, light ? (byte)0 : (byte)255, light ? (byte)0 : (byte)255, light ? (byte)0 : (byte)255));
            button.Resources["ButtonBackgroundPressed"] = new SolidColorBrush(Windows.UI.Color.FromArgb(42, light ? (byte)0 : (byte)255, light ? (byte)0 : (byte)255, light ? (byte)0 : (byte)255));
        }
    }
    private double FolderRowHeight => Math.Max(140, VM.State.IconSize + 62);
    private void SizeFolderPanel()
    {
        if (Root.ActualWidth <= 0 || Root.ActualHeight <= 0) return;
        FolderPanel.Width = Math.Min(640, Math.Max(280, Root.ActualWidth - 48));
        FolderPanel.MaxHeight = Math.Max(200, Root.ActualHeight - 80);
        FolderPanel.Height = Math.Min(FolderPanel.MaxHeight, 176 + 3 * FolderRowHeight);
    }
    private void OpenFolder(string id)
    {
        bool alreadyOpen = FolderOverlay.Visibility == Visibility.Visible;
        CommitFolderTitle();
        folderOpenCompletion.TrySetResult(false);
        folderOpenCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var completion = folderOpenCompletion;
        folderId = id; SizeFolderPanel(); RenderFolder(); FolderOverlay.Visibility = Visibility.Visible;
        FolderScroll.ChangeView(null, 0, null, true);
        int generation = ++folderAnimationGeneration;
        if (alreadyOpen)
        {
            completion.TrySetResult(true);
            FolderTitleDisplay.Focus(FocusState.Programmatic);
            return;
        }
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (generation != folderAnimationGeneration || folderId != id) return;
            FolderPanel.UpdateLayout();
            var visual = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(FolderPanel);
            var batch = visual.Compositor.CreateScopedBatch(Microsoft.UI.Composition.CompositionBatchTypes.Animation);
            batch.Completed += (_, _) => { completion.TrySetResult(generation == folderAnimationGeneration); batch.Dispose(); };
            ++folderPopupAnimationCount; Animate(FolderPanel, 180, true); batch.End();
            if (!ui.AnimationsEnabled) completion.TrySetResult(true);
            FolderTitleDisplay.Focus(FocusState.Programmatic);
        });
    }
    private void BeginFolderTitleEdit()
    {
        if (folderId is null || VM.Folder(folderId) is not { } folder) return;
        editingFolderTitle = true; FolderTitle.Text = folder.Name;
        FolderCloseButton.Visibility = Visibility.Visible;
        FolderTitleDisplay.Visibility = Visibility.Collapsed; FolderTitle.Visibility = Visibility.Visible;
        FolderTitle.Focus(FocusState.Programmatic); FolderTitle.SelectAll();
    }
    private void EndFolderTitleEdit(bool save)
    {
        if (!editingFolderTitle) return;
        editingFolderTitle = false;
        FolderCloseButton.Visibility = Visibility.Collapsed;
        string name = FolderTitle.Text.Trim();
        FolderTitle.Visibility = Visibility.Collapsed; FolderTitleDisplay.Visibility = Visibility.Visible;
        if (folderId is not null && VM.Folder(folderId) is { } folder)
        {
            if (save && name.Length > 0 && folder.Name != name) { VM.Layout.RenameFolder(folder.Id, name); VM.Save(); }
            FolderTitle.Text = folder.Name; FolderTitleText.Text = folder.Name;
        }
        if (FolderOverlay.Visibility == Visibility.Visible) FolderTitleDisplay.Focus(FocusState.Programmatic);
    }
    private void FolderTitleDisplay_Click(object sender, RoutedEventArgs e) => BeginFolderTitleEdit();
    private void FolderCloseButton_LostFocus(object sender, RoutedEventArgs e)
        => DeferFolderTitleCommit();
    private void DeferFolderTitleCommit()
    {
        // LostFocus fires while focus is being transferred. Observe the final target on the next dispatch.
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!editingFolderTitle) return;
            var focused = FocusManager.GetFocusedElement(Root.XamlRoot);
            if (ReferenceEquals(focused, FolderTitle) || ReferenceEquals(focused, FolderCloseButton)) return;
            CommitFolderTitle();
        });
    }
    private void FolderTitleDisplay_KeyDown(object sender, KeyRoutedEventArgs e)
    { if (e.Key == VirtualKey.F2) { BeginFolderTitleEdit(); e.Handled = true; } }
    private void FolderTitle_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (composing || Environment.TickCount64 - compositionEndedAt < 100) return;
        if (e.Key is VirtualKey.Enter or VirtualKey.Escape) { EndFolderTitleEdit(e.Key == VirtualKey.Enter); e.Handled = true; }
    }
}
