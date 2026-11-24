using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using NcerLauncher.Core;
using NcerLauncher.Services;

namespace NcerLauncher;

public sealed partial class MainWindow
{
    private TeachingTip guideTip = null!;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer guideTimer = null!;
    private long guideActivity;
    private bool guideOpenPending;
    private GuideTopic? currentGuide;

    private void InitializeGuidance()
    {
        guideTip = new TeachingTip { IsLightDismissEnabled = true, CloseButtonContent = T("GotIt"), PreferredPlacement = TeachingTipPlacementMode.Top };
        Root.Children.Add(guideTip);
        guideTip.ActionButtonClick += (_, _) =>
        {
            var topic = currentGuide;
            CloseGuidance();
            if (topic?.Page is { } pageName) OpenSettingsPage(pageName);
            else if (topic?.Id == "search") SearchBox.Focus(FocusState.Programmatic);
            else if (topic?.Id == "quick") quickSettings.ShowAt(SettingsButton);
            else OpenSettingsPage("Guide");
        };
        guideTimer = DispatcherQueue.CreateTimer(); guideTimer.Interval = TimeSpan.FromMilliseconds(300);
        guideTimer.Tick += (_, _) => TryShowGuidance();
        Root.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler((_, _) => NoteGuidanceActivity(false)), true);
        Root.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, _) => NoteGuidanceActivity()), true);
        Root.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler((_, _) => NoteGuidanceActivity()), true);
    }
    private void BeginGuidanceOpen()
    {
        CloseGuidance(); VM.Guidance.BeginOpen(); VM.SaveGuidance();
        guideActivity = Environment.TickCount64; guideOpenPending = true;
        // Automated diagnostics control their own clock and must not open tips.
        if (InteractionDataDirectory is null && !Environment.GetCommandLineArgs().Contains("--benchmark-reopen")) guideTimer.Start();
    }
    private void NoteGuidanceActivity(bool close = true)
    {
        guideActivity = Environment.TickCount64;
        if (close && guideTip is not null) guideTip.IsOpen = false;
    }
    private void CloseGuidance()
    {
        guideOpenPending = false; guideTimer?.Stop();
        if (guideTip is not null) guideTip.IsOpen = false;
    }
    private void TryShowGuidance()
    {
        if (!guideOpenPending) return;
        bool busy = transition.State != LauncherVisibility.Visible || !Native.IsWindowVisible(hwnd)
            || Native.GetForegroundWindow() != hwnd || hiding || Searching || dialogOpen || dragId is not null
            || pressedTile is not null || settlingDrag || folderId is not null || VM.IsRefreshing;
        if (busy) { guideActivity = Environment.TickCount64; return; }
        if (Environment.TickCount64 - guideActivity < 2000) return;
        var topic = VM.Guidance.Candidate(VM.State.StartWithWindows, busy);
        if (topic is null) return;
        DisplayGuidance(topic);
    }
    private void DisplayGuidance(GuideTopic topic)
    {
        currentGuide = topic;
        guideTip.Target = topic.Id == "search" ? SearchBox : SettingsButton;
        guideTip.PreferredPlacement = topic.Id == "search" ? TeachingTipPlacementMode.Bottom : TeachingTipPlacementMode.TopLeft;
        guideTip.Title = T(topic.TitleKey); guideTip.Subtitle = T(topic.DescriptionKey);
        guideTip.ActionButtonContent = topic.Page is not null ? T("GoToSettings") : topic.Id == "search" ? T("StartSearch") : topic.Id == "quick" ? T("OpenQuickSettings") : T("ViewGuide");
        guideTip.IsOpen = true;
        VM.Guidance.Shown(topic); VM.SaveGuidance(); guideOpenPending = false; guideTimer.Stop();
    }
}
