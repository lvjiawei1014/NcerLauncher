using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using System.Numerics;
using Windows.Foundation;

namespace NcerLauncher;

public sealed partial class MainWindow
{
    private enum FolderPhase { Closed, Opening, Open, Closing }
    private FolderPhase folderPhase;
    private bool folderMotionRunning => folderPhase is FolderPhase.Opening or FolderPhase.Closing;
    private CompositionPropertySet? folderMotion;
    private readonly List<(Grid Host, UIElement Icon)> folderMovingIcons = [];
    private Button? folderSourceTile;
    private bool FolderAnimationsEnabled => ui.AnimationsEnabled && !accessibility.HighContrast && !interactionReducedMotion;
    private TaskCompletionSource<bool> folderCloseCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly List<CompositionObject> folderMotionObjects = [];

    private void OpenFolder(string id)
    {
        if (VM.Folder(id) is null) return;
        if (folderId == id && folderPhase is FolderPhase.Open or FolderPhase.Opening) return;
        CommitFolderTitle();
        if (folderId == id && folderPhase == FolderPhase.Closing && folderMotion is not null)
        { StartFolderMotion(true); return; }
        bool keepShell = folderPhase == FolderPhase.Open;
        if (folderPhase != FolderPhase.Closed) ResetFolder();
        folderId = id;
        // Prepare hidden, at final layout size. No dispatcher gap with an untransformed panel.
        FolderPanel.Opacity = 0;
        FolderOverlay.Visibility = Visibility.Visible;
        var ordered = VM.OrderedChildren(id);
        RenderFolder(ordered, opening: true);
        folderSample?.GridReady();
        FolderScroll.ChangeView(null, 0, null, true); UpdateFolderLayout();
        folderOpenCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        if (keepShell || !FolderAnimationsEnabled)
        { FolderPanel.Opacity = 1; folderPhase = FolderPhase.Open; RefreshVisibleFolderRows(); SetFolderBackdropProgress(1); folderOpenCompletion.TrySetResult(true); FolderTitleDisplay.Focus(FocusState.Programmatic); return; }
        PrepareFolderMotion(id, 0, ordered);
        ++folderPopupAnimationCount;
        StartFolderMotion(true);
    }
    private void CloseFolder()
    {
        if (folderPhase is FolderPhase.Closed or FolderPhase.Closing) return;
        CommitFolderTitle();
        if (!FolderAnimationsEnabled) { ResetFolder(); return; }
        if (folderId is null) { ResetFolder(); return; }
        if (folderMotion is null)
        {
            UpdateFolderLayout();
            PrepareFolderMotion(folderId, 1, VM.OrderedChildren(folderId));
        }
        StartFolderMotion(false);
    }
    private void PrepareFolderMotion(string id, float progress, IReadOnlyList<string> ordered)
    {
        var panel = ElementCompositionPreview.GetElementVisual(FolderPanel);
        var compositor = panel.Compositor;
        folderMotion = compositor.CreatePropertySet(); folderMotion.InsertScalar("Progress", progress);
        BindFolderBackdrop();
        Rect end = ElementBounds(FolderPanel);
        Rect viewport = ElementBounds(FolderScroll);
        folderSourceTile = AppGrid.Children.OfType<Button>().FirstOrDefault(b => (string)b.Tag == id);
        Rect start = folderSourceTile is null ? new Rect(end.X + end.Width / 2, end.Y + end.Height / 2, end.Width * .94, end.Height * .94) : ElementBounds(TileIcon(folderSourceTile));
        bool anchored = folderSourceTile is not null;
        if (!anchored) start = new Rect(end.X + (end.Width - start.Width) / 2, end.Y + (end.Height - start.Height) / 2, start.Width, start.Height);
        folderMotion.InsertVector3("SmallScale", new((float)(start.Width / end.Width), (float)(start.Height / end.Height), 1));
        folderMotion.InsertVector3("Travel", new((float)(start.X - end.X), (float)(start.Y - end.Y), 0));
        folderMotion.InsertScalar("SmallRadius", (float)(start.Width * .22));
        ElementCompositionPreview.SetIsTranslationEnabled(FolderPanel, true);
        panel.CenterPoint = Vector3.Zero;
        BindFolder(panel, "Scale", "Lerp(m.SmallScale, Vector3(1,1,1), m.Progress)");
        BindFolder(panel, "Translation", "m.Travel * (1-m.Progress)");
        if (!anchored) BindFolder(panel, "Opacity", "m.Progress");
        // A geometric clip keeps the shell's corners round during nonuniform scale.
        FolderPanel.CornerRadius = new CornerRadius(0);
        var geometry = compositor.CreateRoundedRectangleGeometry();
        geometry.Size = new((float)end.Width, (float)end.Height);
        BindFolder(geometry, "CornerRadius", "Vector2(Lerp(m.SmallRadius,28,m.Progress)/Lerp(m.SmallScale.X,1,m.Progress),Lerp(m.SmallRadius,28,m.Progress)/Lerp(m.SmallScale.Y,1,m.Progress))");
        var clip = compositor.CreateGeometricClip(geometry); panel.Clip = clip;
        folderMotionObjects.Add(geometry); folderMotionObjects.Add(clip);
        var content = ElementCompositionPreview.GetElementVisual(FolderContent);
        content.CenterPoint = new((float)FolderContent.ActualWidth / 2, (float)FolderContent.ActualHeight / 2, 0);
        BindFolder(content, "Scale", "Vector3(Lerp(0.18,1,m.Progress)/Lerp(m.SmallScale.X,1,m.Progress),Lerp(0.18,1,m.Progress)/Lerp(m.SmallScale.Y,1,m.Progress),1)");
        BindFolder(content, "Opacity", "Clamp((m.Progress-0.35)/0.65,0,1)");
        FolderMotionLayer.Children.Clear();
        if (anchored)
        {
            for (int i = 0; i < Math.Min(9, ordered.Count); i++)
            {
                if (ordered[i] == dragId) continue;
                if (!folderTiles.TryGetValue(ordered[i], out var tile)) continue;
                var host = (Grid)TileIcon(tile);
                Rect destination = ElementBounds(host);
                if (folderSample is { } sample) sample.Bounds++;
                if (destination.Top < viewport.Top || destination.Bottom > viewport.Bottom) continue;
                double mini = (start.Width * .76 - 4) / 3;
                var origin = new Vector3((float)(start.X + start.Width * .12 + i % 3 * (mini + 2)), (float)(start.Y + start.Height * .12 + i / 3 * (mini + 2)), 0);
                // The host keeps its fixed layout slot while the loaded artwork travels.
                var icon = host.Children[0];
                host.Children.RemoveAt(0);
                FolderMotionLayer.Children.Add(icon);
                ElementCompositionPreview.SetIsTranslationEnabled(icon, true);
                var visual = ElementCompositionPreview.GetElementVisual(icon);
                var move = compositor.CreateExpressionAnimation("Lerp(origin,destination,m.Progress)");
                move.SetReferenceParameter("m", folderMotion); move.SetVector3Parameter("origin", origin);
                move.SetVector3Parameter("destination", new((float)destination.X, (float)destination.Y, 0));
                visual.StartAnimation("Translation", move); move.Dispose();
                var scale = compositor.CreateExpressionAnimation("Vector3(Lerp(small,1,m.Progress),Lerp(small,1,m.Progress),1)");
                scale.SetReferenceParameter("m", folderMotion); scale.SetScalarParameter("small", (float)(mini / VM.State.IconSize));
                visual.StartAnimation("Scale", scale); scale.Dispose();
                host.Opacity = 0; folderMovingIcons.Add((host, icon));
            }
            // The source stays visible throughout: it remains the spatial anchor
            // behind the expanding shell, rather than disappearing and reappearing.
        }
        FolderPanel.Opacity = 1;
        FolderContent.IsHitTestVisible = false;
    }
    private void BindFolder(CompositionObject target, string property, string expression)
    {
        using var animation = folderMotion!.Compositor.CreateExpressionAnimation(expression);
        animation.SetReferenceParameter("m", folderMotion); target.StartAnimation(property, animation);
    }
    private void StartFolderMotion(bool opening)
    {
        if (folderMotion is null) return;
        int generation = ++folderAnimationGeneration;
        folderOpenCompletion.TrySetResult(false); folderCloseCompletion.TrySetResult(false);
        if (opening) folderOpenCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        else folderCloseCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        folderPhase = opening ? FolderPhase.Opening : FolderPhase.Closing;
        var compositor = folderMotion.Compositor;
        var batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
        batch.Completed += (_, _) =>
        {
            batch.Dispose();
            if (generation != folderAnimationGeneration) return;
            if (opening)
            {
                ReleaseFolderMotion(true); folderPhase = FolderPhase.Open;
                RefreshVisibleFolderRows();
                folderOpenCompletion.TrySetResult(true);
                FolderTitleDisplay.Focus(FocusState.Programmatic);
            }
            else { ResetFolder(); folderCloseCompletion.TrySetResult(true); }
        };
        var animation = compositor.CreateScalarKeyFrameAnimation();
        animation.InsertExpressionKeyFrame(0, "this.StartingValue");
        animation.InsertKeyFrame(1, opening ? 1 : 0, compositor.CreateCubicBezierEasingFunction(new(.2f, .8f), new(.2f, 1)));
        animation.Duration = TimeSpan.FromMilliseconds(opening ? 320 : 280);
        folderMotion.StartAnimation("Progress", animation); batch.End();
    }
    private void ReleaseFolderMotion(bool keepBackdrop = false)
    {
        SetFolderBackdropProgress(keepBackdrop ? 1 : 0);
        ElementCompositionPreview.SetIsTranslationEnabled(FolderPanel, true);
        var panel = ElementCompositionPreview.GetElementVisual(FolderPanel);
        foreach (string property in new[] { "Scale", "Translation", "Opacity" }) panel.StopAnimation(property);
        panel.Scale = Vector3.One; panel.Properties.InsertVector3("Translation", Vector3.Zero); panel.Opacity = 1; panel.Clip = null;
        FolderPanel.CornerRadius = new CornerRadius(28); FolderPanel.Opacity = 1;
        var content = ElementCompositionPreview.GetElementVisual(FolderContent);
        content.StopAnimation("Scale"); content.StopAnimation("Opacity"); content.Scale = Vector3.One; content.Opacity = 1;
        FolderContent.IsHitTestVisible = true;
        FolderMotionLayer.Children.Clear();
        foreach (var (host, icon) in folderMovingIcons)
        {
            var visual = ElementCompositionPreview.GetElementVisual(icon);
            visual.StopAnimation("Translation");
            visual.Properties.InsertVector3("Translation", Vector3.Zero);
            visual.StopAnimation("Scale");
            visual.Scale = Vector3.One;
            host.Children.Insert(0, icon);
            host.Opacity = 1;
        }
        folderMovingIcons.Clear();
        if (folderSourceTile is not null)
        {
            folderSourceTile.Opacity = 1; folderSourceTile.IsHitTestVisible = true;
        }
        folderSourceTile = null;
        if (folderMotion is not null) { folderMotion.StopAnimation("Progress"); folderMotion.Dispose(); folderMotion = null; }
        foreach (var item in folderMotionObjects) item.Dispose(); folderMotionObjects.Clear();
    }
    private void ResetFolder()
    {
        bool refreshSource = folderPhase == FolderPhase.Closing;
        var focusTarget = folderPhase == FolderPhase.Closing && dragId is null
            ? AppGrid.Children.OfType<Button>().FirstOrDefault(b => (string)b.Tag == folderId) : null;
        ++folderAnimationGeneration;
        folderOpenCompletion.TrySetResult(false);
        CommitFolderTitle();
        ReleaseFolderMotion();
        folderId = null; folderPhase = FolderPhase.Closed; FolderOverlay.Visibility = Visibility.Collapsed;
        folderCloseCompletion.TrySetResult(true);
        if (refreshSource && loaded) { renderKey = null; Render(); }
        if (focusTarget is not null) AppGrid.Children.OfType<Button>().FirstOrDefault(b => (string)b.Tag == (string)focusTarget.Tag)?.Focus(FocusState.Programmatic);
    }
    private void FinishFolderForResize()
    {
        if (!folderMotionRunning) return;
        if (folderPhase == FolderPhase.Closing) ResetFolder();
        else { ++folderAnimationGeneration; ReleaseFolderMotion(true); folderPhase = FolderPhase.Open; folderOpenCompletion.TrySetResult(true); }
    }
}
