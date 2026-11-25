using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NcerLauncher.Core;
using System.Diagnostics;
using System.Text.Json;
using Windows.Foundation;

namespace NcerLauncher;

public sealed partial class MainWindow
{
    private bool interactionReducedMotion;
    // Explicit opt-in test profile. Scanning is disabled and the instance mutex is
    // separate, so UI regression runs never edit the user's launcher layout.
    internal static string? InteractionDataDirectory => Environment.GetCommandLineArgs()
        .FirstOrDefault(a => a.StartsWith("--interaction-data=")) is { } arg
        ? Path.GetFullPath(arg["--interaction-data=".Length..]) : null;
    private void TraceInteraction(string message)
    {
        if (InteractionDataDirectory is { } directory)
            File.AppendAllText(Path.Combine(directory, "pointer-trace.log"), $"{Environment.TickCount64}: {message}\n");
    }

    private async Task RunInteractionValidationAsync()
    {
        if (InteractionDataDirectory is null || !Environment.GetCommandLineArgs().Contains("--validate-interactions")) return;
        File.WriteAllText(Path.Combine(InteractionDataDirectory, "interaction-error.txt"), "");
        await Task.Delay(1200);
        var checks = new Dictionary<string, bool>();
        var geometryChecks = new List<object>();
        var frameTimes = new List<double>();
        var motionIntervals = new List<double>();
        double lastMotionFrame = 0;
        int lastMotionGeneration = -1;
        var clock = Stopwatch.StartNew();
        EventHandler<object> frame = (_, _) =>
        {
            double now = clock.Elapsed.TotalMilliseconds;
            frameTimes.Add(now);
            if (folderMotionRunning)
            {
                if (lastMotionGeneration == folderAnimationGeneration) motionIntervals.Add(now - lastMotionFrame);
                lastMotionGeneration = folderAnimationGeneration; lastMotionFrame = now;
            }
            else lastMotionGeneration = -1;
        };
        Microsoft.UI.Xaml.Media.CompositionTarget.Rendering += frame;
        try
        {
            checks["SearchUsesSelectedLocale"] = SearchBox.PlaceholderText == (Localization.AppStrings.Language == UiLanguage.Chinese ? "搜索应用" : "Search apps");
            await SaveUiSnapshotAsync("launcher");
            string snapshot = JsonSerializer.Serialize(VM.State);
            string folder = VM.VisibleOrder.First(id => VM.Folder(id) is not null);
            var main = VM.VisibleOrder.Where(id => VM.Folder(id) is null && !Pinned(id)).ToArray();
            string source = main[0], target = main[1];
            var sourceTile = AppGrid.Children.OfType<Button>().First(b => (string)b.Tag == source);
            var icon = ElementBounds(TileIcon(sourceTile));
            pressedTile = sourceTile; pressPoint = pointerPoint = new(icon.X + icon.Width / 2, icon.Y + icon.Height / 2);
            StartDrag();
            dragPreview!.Insert(Math.Min(dragPreview.Order.Count - 1, columns * rows - 1), Pinned); RenderDragPreview();
            checks["PreviewDoesNotMutateState"] = snapshot == JsonSerializer.Serialize(VM.State);
            checks["PreviewReusesTiles"] = AppGrid.Children.Contains(sourceTile);
            EndDrag();
            var settleDeadline = clock.Elapsed + TimeSpan.FromSeconds(3);
            while (settlingDrag && clock.Elapsed < settleDeadline) await Task.Delay(20);
            checks["CancelPreservesState"] = snapshot == JsonSerializer.Serialize(VM.State);
            checks["CancelRestoresSourceOpacity"] = sourceTile.Opacity == 1 && DragLayer.Children.Count == 0;

            // Drive the same screen-space hit testing used by pointer input.
            sourceTile = AppGrid.Children.OfType<Button>().First(b => (string)b.Tag == source);
            icon = ElementBounds(TileIcon(sourceTile));
            pressedTile = sourceTile; pressPoint = pointerPoint = new(icon.X + icon.Width / 2, icon.Y + icon.Height / 2);
            StartDrag();
            var targetBounds = ElementBounds(TileIcon(AppGrid.Children.OfType<Button>().First(b => (string)b.Tag == target)));
            pointerPoint = new(targetBounds.X + targetBounds.Width / 2, targetBounds.Y + targetBounds.Height / 2);
            PositionGhost(); UpdateDrag();
            checks["CenterHitStartsDwell"] = dragPreview!.HoverTarget == target && !dragPreview.GroupReady(Environment.TickCount64);
            checks["MergeProgressVisibleBeforeReady"] = groupFeedbackId == target && groupProgress is not null && !groupPreviewReady;
            dragPreview.Hover(null, 0); dragPreview.Hover(target, Environment.TickCount64 - 360); UpdateDrag();
            checks["StationaryDwellShowsMergeIntent"] = groupWasReady && dragPreview.GroupReady(Environment.TickCount64) && snapshot == JsonSerializer.Serialize(VM.State);
            checks["MergeReadyShowsFolderPreview"] = groupPreviewReady && groupPreview?.Visibility == Visibility.Visible && GroupFeedbackLayer.Children.Count == 1;
            pointerPoint = new(10, 10); UpdateDrag();
            checks["InvalidAreaClearsMerge"] = !dropValid && dragPreview.HoverTarget is null;
            checks["LeavingCenterClearsFeedbackLayer"] = GroupFeedbackLayer.Children.Count == 0;
            EndDrag(); await Task.Delay(220);

            OpenFolder(folder);
            checks["FolderSourceVisibleDuringOpening"] = AppGrid.Children.OfType<Button>().First(b => (string)b.Tag == folder).Opacity == 1;
            await folderOpenCompletion.Task.WaitAsync(TimeSpan.FromSeconds(4));
            checks["FolderOpens"] = folderPhase == FolderPhase.Open && folderId == folder;
            var bounds = ElementBounds(FolderPanel);
            checks["FolderCentered"] = Math.Abs(bounds.X + bounds.Width / 2 - Root.ActualWidth / 2) < 2;
            checks["FolderContentRestored"] = folderMovingIcons.Count == 0 && FolderMotionLayer.Children.Count == 0 && FolderContent.IsHitTestVisible;
            CloseFolder();
            checks["FolderSourceVisibleDuringClosing"] = AppGrid.Children.OfType<Button>().First(b => (string)b.Tag == folder).Opacity == 1;
            await folderCloseCompletion.Task.WaitAsync(TimeSpan.FromSeconds(4));
            checks["FolderCloses"] = folderId is null && FolderOverlay.Visibility == Visibility.Collapsed;
            interactionReducedMotion = true;
            OpenFolder(folder);
            checks["ReducedMotionOpenImmediate"] = folderPhase == FolderPhase.Open && folderMotion is null;
            CloseFolder();
            checks["ReducedMotionCloseImmediate"] = folderPhase == FolderPhase.Closed && FolderOverlay.Visibility == Visibility.Collapsed;
            interactionReducedMotion = false;
            for (int i = 0; i < 20; i++)
            {
                OpenFolder(folder); await Task.Delay(35); CloseFolder(); await Task.Delay(35); OpenFolder(folder);
                await folderOpenCompletion.Task.WaitAsync(TimeSpan.FromSeconds(4));
                CloseFolder(); await folderCloseCompletion.Task.WaitAsync(TimeSpan.FromSeconds(4));
            }
            checks["TwentyReversalsClean"] = folderId is null && folderMotion is null && folderMotionObjects.Count == 0 && FolderMotionLayer.Children.Count == 0;
            checks["SourceVisibleAfterReversals"] = AppGrid.Children.OfType<Button>().First(b => (string)b.Tag == folder).Opacity == 1;
            OpenFolder(folder); await folderOpenCompletion.Task;
            var child = FolderGrid.Children.OfType<Button>().First();
            var childBounds = ElementBounds(TileIcon(child));
            pressedTile = child; pressPoint = pointerPoint = new(childBounds.X + childBounds.Width / 2, childBounds.Y + childBounds.Height / 2);
            StartDrag(); dragPreview!.Insert(3, Pinned); RenderDragPreview();
            pointerPoint = new(100, Root.ActualHeight / 2); outsideSince = Environment.TickCount64 - 400;
            UpdateDrag();
            checks["DragOutsideClosesWithoutMoving"] = dragLeftFolder && snapshot == JsonSerializer.Serialize(VM.State);
            EndDrag(); await folderOpenCompletion.Task.WaitAsync(TimeSpan.FromSeconds(4));
            await dragRestoreCompletion.WaitAsync(TimeSpan.FromSeconds(4));
            checks["CancelRestoresFolder"] = folderId == folder && folderPhase == FolderPhase.Open && snapshot == JsonSerializer.Serialize(VM.State);
            checks["CancelRestoresInteriorPreviewOrder"] = FolderGrid.Children.OfType<Button>().OrderBy(Grid.GetRow).ThenBy(Grid.GetColumn).Select(b => (string)b.Tag).SequenceEqual(VM.OrderedChildren(folder));
            ResetFolder();

            foreach (var extra in main.Take(40)) VM.Layout.MoveInto(extra, folder);
            OpenFolder(folder);
            FinishFolderForResize();
            checks["ResizeRestoresTravelingIcons"] = folderPhase == FolderPhase.Open && folderMovingIcons.Count == 0 &&
                folderTiles.Values.All(tile => ((Grid)TileIcon(tile)).Children.FirstOrDefault() is Controls.AppIcon);
            var largeOrder = VM.OrderedChildren(folder);
            FolderScroll.ChangeView(null, FolderScroll.ScrollableHeight, null, true);
            for (int i = 0; i < 100 && !folderTiles.ContainsKey(largeOrder[^1]); i++) await Task.Delay(20);
            Root.UpdateLayout();
            var last = folderTiles[largeOrder[^1]];
            var preceding = folderTiles[largeOrder[^2]];
            var from = ElementBounds(TileIcon(last));
            var to = ElementBounds(TileIcon(preceding));
            pressedTile = last;
            pressPoint = pointerPoint = new(from.X + from.Width / 2, from.Y + from.Height / 2);
            StartDrag();
            pointerPoint = new(to.X + to.Width * .25, to.Y + to.Height / 2);
            UpdateDrag(true);
            checks["ScrolledDragUsesLogicalSlot"] = folderTiles.Count < largeOrder.Count &&
                dragPreview!.Order[^2] == largeOrder[^1] && last.TabIndex == largeOrder.Count - 2;
            EndDrag(false);
            CloseFolder();
            FinishFolderForResize();
            checks["ResizeDuringCloseCleansMotion"] = folderPhase == FolderPhase.Closed && folderMovingIcons.Count == 0;
            RestoreInteractionSnapshot(snapshot);

            OpenFolder(folder); await folderOpenCompletion.Task;
            child = FolderGrid.Children.OfType<Button>().First();
            string extractedChild = (string)child.Tag;
            childBounds = ElementBounds(TileIcon(child));
            pressedTile = child; pressPoint = pointerPoint = new(childBounds.X + childBounds.Width / 2, childBounds.Y + childBounds.Height / 2);
            StartDrag();
            // In the compact window the centered folder covers more root tiles.
            // Extract onto a visible application outside the folder panel.
            var panelBounds = ElementBounds(FolderPanel);
            var rootTarget = AppGrid.Children.OfType<Button>()
                .Where(b => VM.Folder((string)b.Tag) is null)
                .Select(b => ElementBounds(TileIcon(b)))
                .First(bounds => !Inside(panelBounds, new(bounds.X + bounds.Width * .9, bounds.Y + bounds.Height / 2)));
            pointerPoint = new(rootTarget.X + rootTarget.Width * .9, rootTarget.Y + rootTarget.Height / 2);
            outsideSince = Environment.TickCount64 - 400; UpdateDrag(); UpdateDrag(true); CompleteDragDrop();
            checks["DropDoesNotInterruptFolderClosing"] = folderPhase == FolderPhase.Closing && folderMotion is not null;
            checks["ExtractedGhostTargetsRootTile"] = AppGrid.Children.OfType<Button>().First(b => (string)b.Tag == extractedChild).Opacity == 0;
            await folderCloseCompletion.Task.WaitAsync(TimeSpan.FromSeconds(4));
            checks["ExtractedAppSettlesOnRoot"] = VM.Layout.Parent(extractedChild) is null && DragLayer.Children.Count == 0;
            RestoreInteractionSnapshot(snapshot);

            // Size/font extremes and both themes must retain correct geometry.
            int originalSize = VM.State.IconSize, originalFont = VM.State.NameFontSize;
            string originalTheme = VM.State.Theme;
            foreach (var variant in new[] { (Size: 96, Font: 24, Theme: "Light"), (Size: 56, Font: 10, Theme: "Dark") })
            {
                VM.State.IconSize = variant.Size; VM.State.NameFontSize = variant.Font; VM.State.Theme = variant.Theme;
                ApplyAppearance(); renderKey = null; Render(); Root.UpdateLayout();
                OpenFolder(folder); await folderOpenCompletion.Task;
                // XAML rounds layout to device pixels. Allow one DIP at the boundary.
                double requiredViewport = Math.Min(3 * FolderRowHeight, Root.ActualHeight - 196);
                geometryChecks.Add(new { variant.Theme, variant.Size, variant.Font, PanelHeight = FolderPanel.ActualHeight, ViewportHeight = FolderScroll.ViewportHeight, RequiredViewport = requiredViewport, RootHeight = Root.ActualHeight });
                checks[$"{variant.Theme}Size{variant.Size}Fits"] = FolderPanel.ActualHeight <= Root.ActualHeight - 48 && FolderScroll.ViewportHeight + 1 >= requiredViewport;
                CloseFolder(); await folderCloseCompletion.Task;
            }
            VM.State.IconSize = originalSize; VM.State.NameFontSize = originalFont; VM.State.Theme = originalTheme;
            ApplyAppearance(); renderKey = null; Render(); Root.UpdateLayout();

            if (VM.VisibleOrder.Count() > columns * rows)
            {
                sourceTile = AppGrid.Children.OfType<Button>().First(b => (string)b.Tag == source);
                icon = ElementBounds(TileIcon(sourceTile));
                pressedTile = sourceTile; pressPoint = pointerPoint = new(icon.X + icon.Width / 2, icon.Y + icon.Height / 2);
                StartDrag(); pointerPoint = new(Root.ActualWidth - 20, icon.Y + icon.Height / 2);
                UpdateDrag(); edgeSince = Environment.TickCount64 - 610; UpdateDrag(); Root.UpdateLayout();
                checks["EdgeDwellChangesPreviewPageOnly"] = page == 1 && snapshot == JsonSerializer.Serialize(VM.State);
                var pageTarget = tiles.First(); var destination = ElementBounds(TileIcon(pageTarget));
                pointerPoint = new(destination.X + destination.Width * .9, destination.Y + destination.Height / 2);
                PositionGhost(); UpdateDrag(true); CompleteDragDrop(); await Task.Delay(220);
                checks["CrossPageCommitMatchesPreview"] = VM.VisibleOrder.ToList().IndexOf(source) >= columns * rows;
                VM.CommitDrag(new(source, null, null, target, DragAction.Reorder, null), out _);
                VM.Ordering.SetSmart(null); VM.Save(); page = 0; renderKey = null; Render(); Root.UpdateLayout();
            }

            int saves = 0; void OnChanged() => saves++;
            VM.Changed += OnChanged;
            var beforeOrder = VM.VisibleOrder.ToArray();
            bool noOp = VM.CommitDrag(new(source, null, null, target, DragAction.Reorder, null), out _);
            checks["NoOpDoesNotSwitchSmartMode"] = !noOp && VM.Ordering.IsSmart(null) && saves == 0;
            bool moved = VM.CommitDrag(new(source, null, null, null, DragAction.Reorder, null), out _);
            checks["ReleaseCommitsOnce"] = moved && saves == 1 && !VM.Ordering.IsSmart(null) && VM.VisibleOrder.Last() == source;
            bool grouped = VM.CommitDrag(new(source, null, null, null, DragAction.Group, target), out var newFolder);
            checks["MergeOnlyOnCommit"] = grouped && saves == 2 && newFolder is not null && VM.Folder(newFolder)!.Children.SequenceEqual([target, source]);
            checks["MergeStaysClosed"] = folderId is null;
            checks["CannotNestFolders"] = !VM.CommitDrag(new(newFolder!, null, null, null, DragAction.Group, folder), out _);
            checks["StaleSourceRejected"] = !VM.CommitDrag(new(source, null, null, null, DragAction.Reorder, null), out _);
            bool movedOut = VM.CommitDrag(new(source, newFolder, null, null, DragAction.Reorder, null), out _);
            checks["MoveOutCommitsDestinationOnly"] = movedOut && VM.Layout.Parent(source) is null && !VM.Ordering.IsSmart(null);
            checks["MoveIntoExistingFolder"] = VM.CommitDrag(new(source, null, null, null, DragAction.Group, folder), out _) && VM.Layout.Parent(source) == folder;
            VM.Changed -= OnChanged;
            // Restore the isolated fixture for subsequent real pointer inspection.
            RestoreInteractionSnapshot(snapshot);
            foreach (var check in await VerifySortingIntegrationAsync()) checks[check.Key] = check.Value;
            foreach (var check in await VerifyQuickSettingsAsync()) checks[check.Key] = check.Value;

            var browser = new AppEntry("test:browser-menu", "测试浏览器", @"C:\Browser\Browser.lnk", "Shortcut", @"C:\Browser\chrome.exe")
            {
                HasDefaultShortcutArguments = true
            };
            VM.Apps.Add(browser);
            var browserMenu = BuildMenu(browser.Id);
            try
            {
                browserMenu.ShowAt(Root);
                await Task.Delay(150);
                checks["MissingShortcutOmitsJumpGroups"] = !browserMenu.Items.OfType<MenuFlyoutSeparator>().Any();
                browserMenu.Hide();
                await Task.Delay(150);
                var recent = new Services.RecentItems.Destination(new string('项', 48), null, null);
                browserMenu = BuildMenu(browser.Id, new([new("最近工作区", [recent], true), new("任务", [new("测试任务", null, null)], false)]));
                var entry = browserMenu.Items.OfType<MenuFlyoutItem>().Single(item => Equals(ToolTipService.GetToolTip(item), recent.Title));
                var beforeOpening = browserMenu.Items.ToArray();
                browserMenu.Opening += (_, _) => checks["JumpGroupsReadyAtOpening"] =
                    browserMenu.Items.OfType<MenuFlyoutItem>().Where(item => !item.IsEnabled).Select(item => item.Text)
                        .SequenceEqual(["最近工作区", "任务"]) && browserMenu.Items.SequenceEqual(beforeOpening);
                browserMenu.ShowAt(Root);
                await Task.Delay(350);
                checks["JumpMenuStructureStableWhileOpening"] = browserMenu.Items.SequenceEqual(beforeOpening);
                checks["JumpEntryHasIconAndFullTitle"] = entry.Icon is not null &&
                    Equals(ToolTipService.GetToolTip(entry), new string('项', 48));
                checks["OpenMenuPresenterShowsLoadedEntry"] = Microsoft.UI.Xaml.Media.VisualTreeHelper
                    .GetOpenPopupsForXamlRoot(Root.XamlRoot).Select(popup => popup.Child).OfType<MenuFlyoutPresenter>()
                    .Any(presenter => presenter.Items.Contains(entry));
                checks["JumpTitlesStayCompact"] = CompactJumpTitle("https://example.com/a/very/long/url?query=value") == "example.com"
                    && CompactJumpTitle(new string('项', 80)) == new string('项', 16) + "…";
                browserMenu.Hide();
                await Task.Delay(150);

                var explorerEntries = new Services.RecentItems.MenuEntries([
                    new("已固定", [new("固定目录", null, null)], false),
                    new("常用", [new("常用目录", null, null)], true)
                ]);
                browserMenu = BuildMenu(browser.Id, explorerEntries);
                var explorerRows = browserMenu.Items.SkipWhile(item => item is not MenuFlyoutSeparator)
                    .OfType<MenuFlyoutItem>().Select(item => item.Text);
                checks["ExplorerFolderGroupsAreFlatAndOrdered"] =
                    explorerRows.SequenceEqual(["已固定", "固定目录", "常用", "常用目录"]);
                var pinnedOnly = BuildMenu(browser.Id, explorerEntries with { Groups = [explorerEntries.Groups[0], explorerEntries.Groups[1] with { Items = [] }] });
                checks["ExplorerEmptyGroupsAreOmitted"] = pinnedOnly.Items.OfType<MenuFlyoutSeparator>().Count() == 1
                    && !pinnedOnly.Items.OfType<MenuFlyoutItem>().Any(item => item.Text == T("Frequent"));

                browserMenu = BuildMenu(browser.Id);
                browserMenu.ShowAt(Root);
                await Task.Delay(150);
                checks["BrowserProfileShortcutOmitsGenericTasks"] = !browserMenu.Items.OfType<MenuFlyoutSeparator>().Any();
            }
            finally
            {
                browserMenu.Hide();
                VM.Apps.RemoveAll(app => app.Id == browser.Id);
            }
            foreach (var check in await VerifyBackgroundAsync()) checks[check.Key] = check.Value;
            int guideChanges = 0;
            void GuideChanged() => guideChanges++;
            VM.Changed += GuideChanged;
            var stableTile = AppGrid.Children.First();
            VM.Guidance.MarkUsed("search"); VM.SaveGuidance();
            checks["GuidanceSaveDoesNotRebuildGrid"] = guideChanges == 0 && ReferenceEquals(stableTile, AppGrid.Children.First());
            VM.Changed -= GuideChanged;
            var member = VM.Folder(folder)!.Children.First();
            VM.SetHidden(member, true); VM.SetHidden(folder, true);
            checks["HiddenFolderHasNoRootEntry"] = !VM.VisibleOrder.Contains(folder);
            checks["HiddenItemsRemainInSearch"] = VM.Search.Search(VM.Name(member)).Any(a => a.Id == member);
            string themeBeforeSettings = VM.State.Theme;
            VM.State.Theme = "Light";
            try
            {
                ApplyAppearance();
                var settingsValidation = new SettingsWindow(this);
                foreach (var check in await settingsValidation.VerifyGuideAndHiddenAsync(folder, member)) checks[check.Key] = check.Value;
            }
            finally
            {
                VM.State.Theme = themeBeforeSettings;
                ApplyAppearance();
            }
            RestoreInteractionSnapshot(snapshot);
            VM.State.Guidance.Enabled = true; VM.State.Guidance.Shown.Clear(); VM.State.Guidance.Used.Clear(); VM.State.Guidance.LastShown = null;
            VM.Guidance.BeginOpen(); Activate(); await Task.Delay(200);
            guideOpenPending = true; guideActivity = Environment.TickCount64 - 2500;
            dragId = source; TryShowGuidance();
            checks["ContextTipWaitsForDrag"] = !guideTip.IsOpen && VM.State.Guidance.Shown.Count == 0;
            dragId = null;
            // Policy is tested with a controllable clock in core tests. Render
            // the candidate directly here so foreground changes cannot flake QA.
            if (VM.Guidance.Candidate(false, false) is { } tipTopic) DisplayGuidance(tipTopic);
            await Task.Delay(300);
            checks["ContextTipOpensAtSearchTarget"] = guideTip.IsOpen && currentGuide?.Id == "search" && ReferenceEquals(guideTip.Target, SearchBox);
            checks["ContextTipPersistsShownState"] = VM.State.Guidance.Shown.Contains("search") && VM.State.Guidance.LastShown is not null;
            var popup = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(Root.XamlRoot).Where(p => p.IsOpen)
                .OrderByDescending(p => p.Child is FrameworkElement child ? child.ActualWidth * child.ActualHeight : 0).FirstOrDefault();
            if (popup?.Child is { } guideContent) await SaveUiSnapshotAsync("context-guide", guideContent);
            CloseGuidance();
            checks["ContextTipClosesCleanly"] = !guideTip.IsOpen;
            RestoreInteractionSnapshot(snapshot);
        }
        catch (Exception ex) { checks["UnexpectedException"] = false; File.WriteAllText(Path.Combine(InteractionDataDirectory, "interaction-error.txt"), ex.ToString()); }
        finally { interactionReducedMotion = false; Microsoft.UI.Xaml.Media.CompositionTarget.Rendering -= frame; }
        var intervals = frameTimes.Zip(frameTimes.Skip(1), (a, b) => b - a).Order().ToArray();
        var motion = motionIntervals.Order().ToArray();
        await File.WriteAllTextAsync(Path.Combine(InteractionDataDirectory, "interaction-results.json"), JsonSerializer.Serialize(new
        {
            Checks = checks, Frames = frameTimes.Count,
            FrameIntervalP95Ms = intervals.Length > 0 ? intervals[(int)((intervals.Length - 1) * .95)] : 0,
            MotionFrameIntervalP95Ms = motion.Length > 0 ? motion[(int)((motion.Length - 1) * .95)] : 0,
            Geometry = geometryChecks,
            Note = "CompositionTarget callbacks measure UI scheduling, not physical display frames. Visual verification is also required."
        }, new JsonSerializerOptions { WriteIndented = true }));
    }
    private void RestoreInteractionSnapshot(string snapshot)
    {
        var saved = JsonSerializer.Deserialize<LauncherState>(snapshot)!;
        VM.State.Order = saved.Order; VM.State.Folders = saved.Folders;
        VM.State.DirectorySmartSort = saved.DirectorySmartSort; VM.State.PlacementOverrides = saved.PlacementOverrides;
        VM.State.Pins = saved.Pins;
        VM.State.Hidden = saved.Hidden;
        VM.State.Guidance.Enabled = saved.Guidance.Enabled; VM.State.Guidance.Shown = saved.Guidance.Shown;
        VM.State.Guidance.Used = saved.Guidance.Used; VM.State.Guidance.Opens = saved.Guidance.Opens;
        VM.State.Guidance.Launches = saved.Guidance.Launches; VM.State.Guidance.LastShown = saved.Guidance.LastShown;
        VM.Save(); renderKey = null; Render(); Root.UpdateLayout();
    }
}
