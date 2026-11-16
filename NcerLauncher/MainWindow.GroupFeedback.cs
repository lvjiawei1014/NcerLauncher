using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using System.Numerics;

namespace NcerLauncher;

public sealed partial class MainWindow
{
    private Border? groupFeedback;
    private ProgressRing? groupProgress;
    private Grid? groupPreview;
    private string? groupFeedbackId;
    private bool groupPreviewReady;

    private void UpdateGroupFeedback(string id, double progress)
    {
        var tile = AppGrid.Children.OfType<Button>().FirstOrDefault(b => (string)b.Tag == id);
        if (tile is null) { ClearGroupFeedback(); return; }
        double size = VM.State.IconSize;
        if (groupFeedbackId != id)
        {
            ClearGroupFeedback(); groupFeedbackId = id;
            var accent = (Brush)Application.Current.Resources["SystemControlHighlightAccentBrush"];
            groupFeedback = new Border
            {
                Width = size + 30, Height = size + 30, CornerRadius = new CornerRadius((size + 30) * .22),
                BorderBrush = accent, BorderThickness = new Thickness(2),
                Background = new SolidColorBrush(Windows.UI.Color.FromArgb(45, 128, 128, 128))
            };
            groupProgress = new ProgressRing { Width = size + 24, Height = size + 24, IsIndeterminate = false, Minimum = 0, Maximum = 100, Foreground = accent };
            groupPreview = new Grid { Width = size, Height = size, Visibility = Visibility.Collapsed };
            var content = new Grid(); content.Children.Add(groupProgress); content.Children.Add(groupPreview);
            groupFeedback.Child = content; GroupFeedbackLayer.Children.Add(groupFeedback);
        }
        var bounds = ElementBounds(TileIcon(tile));
        Canvas.SetLeft(groupFeedback!, bounds.X + bounds.Width / 2 - (size + 30) / 2);
        Canvas.SetTop(groupFeedback!, bounds.Y + bounds.Height / 2 - (size + 30) / 2);
        if (ui.AnimationsEnabled) groupProgress!.Value = progress * 100;
        else groupProgress!.Value = progress >= 1 ? 100 : 0;
        if (progress < 1 || groupPreviewReady) return;
        groupPreviewReady = true;
        groupFeedback!.BorderThickness = new Thickness(3);
        groupFeedback.Background = CreatePopupBackground(Root.ActualTheme == ElementTheme.Light, !ui.AdvancedEffectsEnabled);
        groupProgress!.Visibility = Visibility.Collapsed;
        groupPreview!.Visibility = Visibility.Visible;
        var items = VM.Folder(id) is null ? new[] { id, dragId! } : VM.OrderedChildren(id).Take(8).Append(dragId!).ToArray();
        var miniatures = new Canvas { Width = size * .76, Height = size * .76, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        double mini = (size * .76 - 4) / 3;
        for (int i = 0; i < items.Length; i++)
        {
            var icon = CreateIcon(items[i], mini, true);
            Canvas.SetLeft(icon, i % 3 * (mini + 2)); Canvas.SetTop(icon, i / 3 * (mini + 2)); miniatures.Children.Add(icon);
        }
        groupPreview.Children.Add(miniatures);
        if (ui.AnimationsEnabled)
        {
            var visual = ElementCompositionPreview.GetElementVisual(groupPreview);
            visual.CenterPoint = new((float)size / 2, (float)size / 2, 0);
            var animation = visual.Compositor.CreateVector3KeyFrameAnimation();
            animation.InsertKeyFrame(0, new(.7f, .7f, 1)); animation.InsertKeyFrame(1, Vector3.One);
            animation.Duration = TimeSpan.FromMilliseconds(160); visual.StartAnimation("Scale", animation);
        }
    }
    private void ClearGroupFeedback()
    {
        GroupFeedbackLayer.Children.Clear(); groupFeedback = null; groupProgress = null; groupPreview = null;
        groupFeedbackId = null; groupPreviewReady = false;
    }
}
