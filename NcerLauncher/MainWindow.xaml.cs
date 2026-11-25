using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using NcerLauncher.Services;
using NcerLauncher.ViewModels;
using System.Numerics;
using Windows.System;
using Windows.UI.ViewManagement;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace NcerLauncher;

public sealed partial class MainWindow : Window
{
    public LauncherViewModel VM { get; } = new(InteractionDataDirectory, null, null);
    private readonly nint hwnd;
    private readonly ShellIntegration shell;
    private readonly OutsideClickMonitor outsideClicks;
    private readonly UISettings ui = new();
    private readonly AccessibilitySettings accessibility = new();
    private readonly WindowTransition transition;
    private readonly TaskCompletionSource rootReady = new();
    private bool initializing, opacityAvailable = true;
    private int notificationStateBefore;
    private bool TransitionEffects => ui.AnimationsEnabled && ui.AdvancedEffectsEnabled && !accessibility.HighContrast;
    private bool AnimateLauncherTransition => TransitionEffects &&
        (VM.State.HideWallpaper ? SystemBackdrop is UnblurredBackdrop : opacityAvailable);
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer refreshTimer;
    private SettingsWindow? settings;
    private int page, columns = 7, rows = 5, selection, visibilityGeneration;
    private bool composing, exiting, hiding, loaded, filePickerOpen;
    private int openMenuCount;
    private ContentDialog? activeDialog;
    private bool dialogOpen => activeDialog is not null || openMenuCount > 0 || filePickerOpen;
    private readonly bool keepOpenForDiagnostics = Environment.GetCommandLineArgs().Any(a => a is "--keep-open" or "--benchmark-reopen");
    private long compositionEndedAt;
    private string? folderId, dragId;
    private List<Button> tiles = [];
    private long lastWheel;
    private bool Searching => !string.IsNullOrWhiteSpace(SearchBox.Text);
    public MainWindow()
    {
        InitializeComponent();
        ApplyLocalizedText();
        Root.PreviewKeyDown += (_, _) => ++contextRequestVersion;
        Root.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, _) => ++contextRequestVersion), true);
        wallpaperBackground = Root.Background;
        InitializeQuickSettings();
        InitializeDragInteraction();
        InitializeGuidance();
        ApplyInputAndFolderAppearance(false, accessibility.HighContrast || !ui.AdvancedEffectsEnabled);
        hwnd = WindowNative.GetWindowHandle(this);
        Native.SHQueryUserNotificationState(out notificationStateBefore);
        Native.SuppressFullscreenClassification(hwnd);
        transition = new(DispatcherQueue, ApplyTransitionFrame);
        Native.HideFromTaskbar(hwnd);
        AppWindow.Title = "NcerLauncher";
        AppWindow.IsShownInSwitchers = false;
        var presenter = OverlappedPresenter.Create();
        presenter.SetBorderAndTitleBar(false, false); presenter.IsResizable = false;
        AppWindow.SetPresenter(presenter);
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"));
        shell = new(hwnd, T);
        outsideClicks = new(hwnd, () => DispatcherQueue.TryEnqueue(() =>
        {
            if (!initializing && !hiding && !filePickerOpen && activeDialog is null &&
                transition.State is LauncherVisibility.Visible or LauncherVisibility.Opening)
            {
                quickSettings.Hide();
                HideLauncher();
            }
        }));
        shell.Toggle += () => { if (transition.State is LauncherVisibility.Visible or LauncherVisibility.Opening || initializing) HideLauncher(); else ShowLauncher(); };
        shell.Open += ShowLauncher; shell.Settings += OpenSettings;
        shell.Refresh += async () => await VM.RefreshAsync(); shell.Exit += ExitApp;
        shell.DisplayChanged += () => DispatcherQueue.TryEnqueue(() => { Native.SuppressFullscreenClassification(hwnd); wallpaperChecked = DateTime.MinValue; if (Native.IsWindowVisible(hwnd)) { PositionWindow(); RefreshWallpaper(true); } });
        ApplyHotkey();
        VM.Changed += () => { EndDrag(false); if (!animateReflow) FinishFolderForResize(); visualRevision++; if (loaded) Render(); };
        VM.PropertyChanged += (_, _) => { StatusText.Text = VM.Status; if (loaded) EmptyState.Visibility = tiles.Count == 0 && !VM.IsRefreshing ? Visibility.Visible : Visibility.Collapsed; };
        Root.Loaded += async (_, _) =>
        {
            loaded = true; ApplyAppearance(); CenterSearchContent(); Render(); rootReady.TrySetResult();
            if (InteractionDataDirectory is null) await VM.RefreshAsync();
            StartStoreTrailerCapture();
            await RunReopenBenchmarkAsync();
            await RunFolderBenchmarkAsync();
            await RunInteractionValidationAsync();
#if !MSIX
            await RunTaskbarValidationAsync();
#endif
            await RunDisplayModeValidationAsync();
        };
        Root.ActualThemeChanged += (_, _) => ApplyWindowOutline();
        Root.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler(Wheel), true);
        Activated += (_, e) => { Native.SuppressFullscreenClassification(hwnd); AppWindow.IsShownInSwitchers = false; Native.HideFromTaskbar(hwnd); ApplyLauncherFrame(); if (e.WindowActivationState == WindowActivationState.Deactivated && (dragId is not null || pressedTile is not null)) EndDrag(false); if (e.WindowActivationState == WindowActivationState.Deactivated && !initializing && !keepOpenForDiagnostics && !dialogOpen && dragId is null && !hiding) HideLauncher(); };
        AppWindow.Closing += (_, e) => { if (!exiting) { e.Cancel = true; HideLauncher(); } };
        ui.ColorValuesChanged += (_, _) => DispatcherQueue.TryEnqueue(ApplyAppearance);
        shell.AppearanceChanged += () => DispatcherQueue.TryEnqueue(() => { ApplyAppearance(); wallpaperChecked = DateTime.MinValue; if (Native.IsWindowVisible(hwnd)) RefreshWallpaper(true); });
        refreshTimer = DispatcherQueue.CreateTimer(); refreshTimer.Interval = TimeSpan.FromMinutes(2);
        refreshTimer.Tick += async (_, _) => { if (InteractionDataDirectory is null && !Native.IsWindowVisible(hwnd) && !dialogOpen && dragId is null) await VM.RefreshAsync(); }; refreshTimer.Start();
        InitializeActivation();
    }
    public bool ApplyHotkey()
    {
        bool ok = shell.SetHotkey(VM.State.HotkeyModifiers, VM.State.HotkeyKey);
        if (!ok) VM.Report(T("HotkeyInUse"));
        return ok;
    }
    partial void StartStoreTrailerCapture();
    private void PositionWindow()
    {
        Native.GetCursorPos(out var point);
        var monitor = primaryMonitor ? Native.MonitorFromPoint(default, 1) : Native.MonitorFromPoint(point, 2);
        var info = new Native.MONITORINFO { Size = (uint)System.Runtime.InteropServices.Marshal.SizeOf<Native.MONITORINFO>() };
        Native.GetMonitorInfo(monitor, ref info);
        if (WindowedMode)
        {
            var work = info.Work;
            double scale = Native.GetDpiForWindow(hwnd) / 96.0;
            int width = Math.Min((int)(960 * scale), work.Right - work.Left - 32);
            int height = Math.Min((int)(680 * scale), work.Bottom - work.Top - 32);
            Native.SetWindowPos(hwnd, (nint)(-1), work.Left + (work.Right - work.Left - width) / 2,
                work.Top + (work.Bottom - work.Top - height) / 2, width, height, 0x10);
            ApplyLauncherFrame();
            return;
        }
        var r = info.Monitor;
        Native.SetWindowPos(hwnd, (nint)(-1), r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top, 0x10);
    }
    private async Task EnsureRootReadyAsync()
    {
        if (loaded) return;
        if (initializing) { await rootReady.Task; return; }
        initializing = true;
        opacityAvailable = Native.SetWindowOpacity(hwnd, 0);
        Native.HideFromTaskbar(hwnd); AppWindow.IsShownInSwitchers = false;
        Activate();
        await rootReady.Task;
        Native.ShowWindow(hwnd, 0);
        initializing = false;
        if (VM.State.HideWallpaper) ApplyAppearance();
    }
    public async void InitializeInBackground()
    {
        await EnsureRootReadyAsync(); RefreshWallpaper();
        await ReportBackgroundStartupAsync();
    }
    public void ShowLauncher() { primaryMonitor = false; ShowLauncherCore(); }
    private async void ShowLauncherCore()
    {
        int generation = ++visibilityGeneration;
        await EnsureRootReadyAsync();
        if (generation != visibilityGeneration || exiting) return;
#if !MSIX
        openedAt = unchecked((uint)Environment.TickCount);
#endif
        hiding = false; page = 0; selection = 0;
        BeginGuidanceOpen();
        int revisionBeforeOrdering = visualRevision;
        if (VM.BeginOrderingSession() && visualRevision == revisionBeforeOrdering) ++visualRevision;
        SearchBox.Text = ""; ResetFolder(); PositionWindow(); ApplyAppearance();
        Native.SuppressFullscreenClassification(hwnd);
        ApplyDisplayMode();
        PositionWindow();
        AppWindow.IsShownInSwitchers = false; Native.HideFromTaskbar(hwnd);
        Render(); ApplyTransitionFrame(transition.Progress);
        Native.ShowWindow(hwnd, 5); Activate(); Native.SetForegroundWindow(hwnd);
        AppWindow.IsShownInSwitchers = false; Native.HideFromTaskbar(hwnd);
        ApplyLauncherFrame();
        outsideClicks.Start();
        SearchBox.Focus(FocusState.Programmatic);
        _ = transition.MoveTo(true, AnimateLauncherTransition);
        RefreshWallpaper();
    }
    public async void HideLauncher()
    {
        ++contextRequestVersion;
        if (hiding || (!initializing && transition.State == LauncherVisibility.Hidden)) return;
#if !MSIX
        lastVisibleInterval = (openedAt, unchecked((uint)Environment.TickCount));
#endif
        outsideClicks.Dispose();
        CloseGuidance();
        EndDrag(false);
        hiding = true; int generation = ++visibilityGeneration;
        await transition.MoveTo(false, AnimateLauncherTransition);
        if (generation != visibilityGeneration) return;
        Native.ShowWindow(hwnd, 0); hiding = false;
        // Prepare the default page while hidden, including after search or folder navigation.
        page = 0; selection = 0; ResetFolder(); SearchBox.Text = ""; Render();
    }
    public void ExitApp()
    {
        outsideClicks.Dispose();
        activationServer?.Dispose();
#if !MSIX
        taskbarEntry?.Dispose();
#endif
        exiting = true; ++visibilityGeneration; transition.Stop(); refreshTimer.Stop(); EndDrag(false); ResetFolder(); VM.Save(); VM.Usage.FlushAsync().GetAwaiter().GetResult(); shell.Dispose();
        DisposeFolderBackdrop(); wallpaperBlend?.Dispose(); SystemBackdrop = null; settings?.Close(); Close(); Application.Current.Exit();
    }
    public void ApplyAppearance()
    {
        ApplyLauncherFrame();
        Root.RequestedTheme = VM.State.Theme switch { "Light" => ElementTheme.Light, "Dark" => ElementTheme.Dark, _ => ElementTheme.Default };
        bool light = Root.ActualTheme == ElementTheme.Light;
        ApplyWindowOutline();
        bool opaque = accessibility.HighContrast || !ui.AdvancedEffectsEnabled;
        ApplyBackgroundAppearance(light, opaque);
        StatusText.Foreground = new SolidColorBrush(light ? Colors.Black : Colors.White);
        ApplyInputAndFolderAppearance(light, opaque);
        RefreshFolderBackdrop();
        RefreshLauncherTransition();
    }
    private void RefreshLauncherTransition()
    {
        if (!loaded || initializing || exiting) return;
        if (!AnimateLauncherTransition && transition.State is LauncherVisibility.Opening or LauncherVisibility.Closing)
            _ = transition.MoveTo(transition.State == LauncherVisibility.Opening, false);
        else
            ApplyTransitionFrame(transition.Progress);
    }
    private void ApplyTransitionFrame(double progress)
    {
        if (!VM.State.HideWallpaper && opacityAvailable)
            opacityAvailable = Native.SetWindowOpacity(hwnd, TransitionEffects ? progress : (progress > 0 ? 1 : 0));
        // Fade the XAML scene while keeping the DWM backdrop and its per-pixel alpha intact.
        ElementCompositionPreview.GetElementVisual(Root).Opacity =
            VM.State.HideWallpaper && AnimateLauncherTransition ? (float)progress : 1;
        var visual = ElementCompositionPreview.GetElementVisual(Surface);
        visual.CenterPoint = new Vector3((float)Surface.ActualWidth / 2, (float)Surface.ActualHeight / 2, 0);
        visual.Scale = new Vector3(AnimateLauncherTransition ? (float)(.94 + .06 * progress) : 1);
        ApplyWallpaperReveal(progress);
        if (Environment.GetCommandLineArgs().Contains("--benchmark-reopen")) transitionTrace.Add(new { TimeMs = Environment.TickCount64, Progress = progress, State = transition.State.ToString(), NativeOpacityAvailable = opacityAvailable });
    }
    private void Animate(UIElement element, int milliseconds, bool appearing, bool slide = false)
    {
        var visual = ElementCompositionPreview.GetElementVisual(element);
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        visual.StopAnimation("Opacity"); visual.StopAnimation("Scale"); visual.StopAnimation("Translation");
        visual.Opacity = 1; visual.Scale = Vector3.One; visual.Properties.InsertVector3("Translation", Vector3.Zero);
        if (!ui.AnimationsEnabled) return;
        var opacity = visual.Compositor.CreateScalarKeyFrameAnimation(); opacity.InsertKeyFrame(0, appearing ? 0 : 1); opacity.InsertKeyFrame(1, appearing ? 1 : 0); opacity.Duration = TimeSpan.FromMilliseconds(milliseconds); visual.StartAnimation("Opacity", opacity);
        if (appearing)
        {
            var motion = visual.Compositor.CreateVector3KeyFrameAnimation(); motion.Duration = opacity.Duration;
            if (slide) { motion.InsertKeyFrame(0, new Vector3(40, 0, 0)); motion.InsertKeyFrame(1, Vector3.Zero); visual.StartAnimation("Translation", motion); }
            else { visual.CenterPoint = new Vector3((float)element.ActualSize.X / 2, (float)element.ActualSize.Y / 2, 0); motion.InsertKeyFrame(0, new Vector3(.96f, .96f, 1)); motion.InsertKeyFrame(1, Vector3.One); visual.StartAnimation("Scale", motion); }
        }
    }
    private void Render()
    {
        if (!loaded) return;
        double tileHeight = MinimumTileHeight;
        columns = Math.Clamp((int)((Root.ActualWidth - (WindowedMode ? 32 : 64)) / (WindowedMode ? 120 : 150)), 1, 7);
        rows = Math.Clamp((int)((Root.ActualHeight - LayoutChromeHeight) / tileHeight), 1, 5);
        var key = (visualRevision, page, SearchBox.Text, columns, rows, Root.ActualWidth, Root.ActualHeight);
        if (renderKey == key) return;
        renderKey = key;
        renderRebuildCount++;
        Surface.ContextFlyout = BuildDirectoryMenu(null);
        AppGrid.Width = Math.Min(1200, Math.Max(1, Root.ActualWidth - (WindowedMode ? 40 : 96)));
        AppGrid.HorizontalAlignment = HorizontalAlignment.Center;
        var all = Searching ? VM.Search.SearchWithPaths(SearchBox.Text).Select(a => a.App.Id).ToList() : VM.VisibleOrder.ToList();
        int capacity = columns * rows;
        int count = Math.Max(1, (all.Count + capacity - 1) / capacity);
        page = Math.Clamp(page, 0, count - 1);
        var displayed = Searching ? all : all.Skip(page * capacity).Take(capacity).ToList();
        AppGrid.RowDefinitions.Clear(); AppGrid.ColumnDefinitions.Clear();
        for (int i = 0; i < columns; i++) AppGrid.ColumnDefinitions.Add(new ColumnDefinition());
        int displayRows = Searching ? Math.Max(1, (displayed.Count + columns - 1) / columns) : rows;
        for (int i = 0; i < displayRows; i++) AppGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(MainRowHeight) });
        ReconcileTiles(AppGrid, displayed, columns, false, animateReflow);
        tiles = AppGrid.Children.OfType<Button>().OrderBy(Grid.GetRow).ThenBy(Grid.GetColumn).ToList();
        AppScroll.VerticalScrollBarVisibility = Searching ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        AppScroll.VerticalScrollMode = Searching ? ScrollMode.Enabled : ScrollMode.Disabled;
        EmptyState.Visibility = displayed.Count == 0 && !VM.IsRefreshing ? Visibility.Visible : Visibility.Collapsed;
        Pages.Children.Clear(); Pages.Visibility = Searching ? Visibility.Collapsed : Visibility.Visible;
        for (int i = 0; i < count; i++)
        {
            int target = i;
            var dot = new Button { Content = "●", FontSize = 10, Padding = new Thickness(4), MinWidth = 24, MinHeight = 28, Background = new SolidColorBrush(Colors.Transparent), BorderThickness = new Thickness(0), Opacity = page == i ? 1 : .35 };
            AutomationProperties.SetName(dot, TF("PageOf", i + 1, count)); dot.Click += (_, _) => { page = target; selection = 0; Render(); Animate(AppGrid, 220, true, true); }; Pages.Children.Add(dot);
        }
        StatusText.Text = VM.Status;
        if (folderId is not null && !folderMotionRunning) RenderFolder();
    }
    private Button CreateTile(string id, bool inFolder)
    {
        var panel = new StackPanel { Spacing = WindowedMode ? 4 : 8, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        int size = VM.State.IconSize;
        var iconHost = new Grid { Width = size, Height = size };
        iconHost.Children.Add(CreateIcon(id, size));
        if (VM.State.Pins.ContainsKey(id)) iconHost.Children.Add(new FontIcon { Glyph = "\uE718", FontSize = 12, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false });
        panel.Children.Add(iconHost);
        var text = new TextBlock { Text = VM.Name(id), FontSize = VM.State.NameFontSize, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis, Width = WindowedMode ? 100 : 120, Height = NameHeight };
        panel.Children.Add(text);
        if (Searching) { var name = VM.FolderName(id); var path = new TextBlock { Text = name, FontSize = 11, Opacity = .6, TextAlignment = TextAlignment.Center, MaxWidth = 120, Height = 16, TextTrimming = TextTrimming.CharacterEllipsis }; ToolTipService.SetToolTip(path, name); panel.Children.Add(path); }
        var button = new Button { Content = panel, Tag = id, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Width = WindowedMode ? 116 : 140, Padding = new Thickness(WindowedMode ? 4 : 7), Background = new SolidColorBrush(Colors.Transparent), BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(14) };
        string accessibleName = VM.State.Pins.ContainsKey(id) ? TF("PinnedName", VM.Name(id)) : VM.Name(id);
        ToolTipService.SetToolTip(button, accessibleName); AutomationProperties.SetName(button, accessibleName);
        button.Click += (_, _) => { if (Environment.TickCount64 >= suppressClickUntil) ActivateTile(id); };
        button.ContextRequested += TileContextRequested;
        button.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(TilePointerPressed), true);
        return button;
    }
    private Controls.AppIcon CreateIcon(string id, double size, bool miniature = false)
    {
        iconCreateCount++;
        var icon = new Controls.AppIcon(size, VM.Folder(id) is not null || VM.State.ShowIconBackground);
        if (VM.Folder(id) is { } folder)
        {
            if (miniature) { icon.SetFolderGlyph(); return icon; }
            var preview = new Grid { ColumnSpacing = 2, RowSpacing = 2 };
            for (int i = 0; i < 3; i++) { preview.ColumnDefinitions.Add(new()); preview.RowDefinitions.Add(new()); }
            int index = 0;
            foreach (string child in VM.OrderedChildren(folder.Id).Take(9))
            {
                var small = CreateIcon(child, (size * .76 - 4) / 3, true);
                Grid.SetRow(small, index / 3); Grid.SetColumn(small, index++ % 3); preview.Children.Add(small);
            }
            icon.SetContent(preview);
        }
        else LoadIcon(icon, id);
        return icon;
    }
    private async void LoadIcon(Controls.AppIcon icon, string id)
    {
        if (VM.Find(id) is not { } app) return;
        var bitmap = await GetIconAsync(app);
        if (bitmap is not null) icon.SetImage(bitmap);
    }
    private void ActivateTile(string id)
    {
        if (VM.Folder(id) is not null) { OpenFolder(id); }
        else if (VM.Launch(id)) HideLauncher();
    }
    private MenuFlyout BuildMenu(string id, RecentItems.MenuEntries? entries = null)
    {
        var menu = new MenuFlyout();
        void Item(string label, IconElement icon, Action action)
        {
            var item = new MenuFlyoutItem { Text = label, Icon = icon };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        bool pinned = VM.State.Pins.ContainsKey(id);
        bool hidden = VM.State.Hidden.Contains(id);
        bool folder = VM.Folder(id) is not null;
        Item(T("Open"), new SymbolIcon(folder ? Symbol.OpenLocal : Symbol.OpenWith), () => ActivateTile(id));
        Item(T("Rename"), new SymbolIcon(Symbol.Rename), () => Rename(id));
        Item(pinned ? T("Unpin") : T("Pin"), new SymbolIcon(pinned ? Symbol.UnPin : Symbol.Pin), () => VM.TogglePin(id));
        if (VM.Layout.Parent(id) is not null)
            Item(T("MoveToHome"), new SymbolIcon(Symbol.Home), () => VM.MoveForUser(id, null));
        Item(hidden ? T("Unhide") : folder ? T("HideFolder") : T("HideApp"),
            hidden ? new SymbolIcon(Symbol.View) : new FontIcon { Glyph = "\uED1A", FontFamily = new FontFamily("Segoe Fluent Icons") },
            () => VM.SetHidden(id, !VM.State.Hidden.Contains(id)));
        if (VM.Folder(id) is null)
        {
            if (VM.Find(id)?.Location is { } location) Item(T("OpenFileLocation"), new SymbolIcon(Symbol.OpenLocal), () => { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe") { Arguments = "/select,\"" + location + "\"", UseShellExecute = true }); } catch (Exception ex) { VM.Report(TextError("OpenFailed", ex)); } });
        }
        if (entries is not null && VM.Find(id) is { } app)
        {
            foreach (var group in entries.Groups)
            {
                if (group.Items.Count == 0) continue;
                menu.Items.Add(new MenuFlyoutSeparator());
                if (group.Title is { } heading)
                {
                    var label = new MenuFlyoutItem { Text = CompactJumpTitle(heading), IsEnabled = false, MaxWidth = 320 };
                    ToolTipService.SetToolTip(label, heading);
                    menu.Items.Add(label);
                }
                foreach (var destination in group.Items)
                    menu.Items.Add(CreateJumpItem(app, destination, group.IsHistory));
            }
        }
        StyleMenu(menu);
        return menu;
    }
    private MenuFlyout BuildDirectoryMenu(string? parent)
    {
        var menu = new MenuFlyout();
        if (parent is null)
        {
            var create = new MenuFlyoutItem { Text = T("NewFolderMenu"), Icon = new SymbolIcon(Symbol.NewFolder) };
            create.Click += async (_, _) => await CreateFolderAsync();
            menu.Items.Add(create);
        }

        var sorting = new MenuFlyoutSubItem { Text = T("SortMode"), Icon = new SymbolIcon(Symbol.Sort) };
        foreach (bool smart in new[] { true, false })
        {
            var item = new RadioMenuFlyoutItem
            {
                Text = smart ? T("SmartSort") : T("ManualSort"),
                GroupName = "DirectorySorting",
                IsChecked = VM.Ordering.IsSmart(parent) == smart
            };
            item.Click += (_, _) =>
            {
                if (VM.Ordering.IsSmart(parent) != smart) VM.SetSmartSort(parent, smart);
            };
            sorting.Items.Add(item);
        }
        menu.Items.Add(sorting);
        StyleMenu(menu);
        return menu;
    }
    private async void Rename(string id)
    {
        var name = await Prompt(T("Rename"), VM.Name(id)); if (name is null) return;
        if (VM.Folder(id) is not null) VM.Layout.RenameFolder(id, name); else VM.State.Aliases[id] = name; VM.Save();
    }
    private async Task CreateFolderAsync()
    {
        var name = await Prompt(T("NewFolder"), T("NewFolder"));
        if (name is null) return;
        VM.Layout.CreateEmptyFolder(name);
        VM.Save();
    }
    private async Task<string?> Prompt(string title, string value)
    {
        var field = new TextBox { Text = value, MaxLength = 60, Header = T("Name"), PlaceholderText = T("EnterName"), MinWidth = 240 };
        var dialog = CreateLauncherDialog(title, field, T("Save"));
        dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(value);
        field.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(field.Text);
        dialog.Opened += (_, _) => { field.Focus(FocusState.Programmatic); field.SelectAll(); };
        return await ShowLauncherDialogAsync(dialog) == ContentDialogResult.Primary ? field.Text.Trim() : null;
    }
    public async Task AddApplicationAsync(nint? owner = null)
    {
        if (filePickerOpen || activeDialog is not null) return;
        filePickerOpen = true;
        try { var picker = new FileOpenPicker { CommitButtonText = T("AddApp") }; InitializeWithWindow.Initialize(picker, owner ?? hwnd); picker.FileTypeFilter.Add(".exe"); picker.FileTypeFilter.Add(".lnk"); var file = await picker.PickSingleFileAsync(); if (file is not null) await VM.AddAsync(file.Path); }
        catch (Exception ex) { VM.Report(TextError("AddFailed", ex)); }
        finally { filePickerOpen = false; }
    }
    private void RenderFolder(IReadOnlyList<string>? children = null, bool opening = false)
    {
        SizeFolderPanel();
        if (folderId is null || VM.Folder(folderId) is not { } folder) { CloseFolder(); return; }
        FolderTitleText.Text = folder.Name;
        FolderPanel.ContextFlyout = BuildDirectoryMenu(folder.Id);
        if (!editingFolderTitle) FolderTitle.Text = folder.Name;
        int folderColumns = Math.Clamp((int)((FolderPanel.Width - 56) / 140), 2, 4);
        while (FolderGrid.ColumnDefinitions.Count < folderColumns) FolderGrid.ColumnDefinitions.Add(new());
        while (FolderGrid.ColumnDefinitions.Count > folderColumns) FolderGrid.ColumnDefinitions.RemoveAt(FolderGrid.ColumnDefinitions.Count - 1);
        children ??= VM.OrderedChildren(folder.Id);
        int rowCount = (children.Count + folderColumns - 1) / folderColumns;
        var height = new GridLength(FolderRowHeight);
        while (FolderGrid.RowDefinitions.Count > rowCount) FolderGrid.RowDefinitions.RemoveAt(FolderGrid.RowDefinitions.Count - 1);
        while (FolderGrid.RowDefinitions.Count < rowCount) FolderGrid.RowDefinitions.Add(new() { Height = height });
        if (rowCount > 0 && FolderGrid.RowDefinitions[0].Height != height)
            foreach (var row in FolderGrid.RowDefinitions) row.Height = height;
        folderOrder = children;
        RenderFolderRows(children, opening ? 0 : FolderScroll.VerticalOffset, animateReflow, force: true);
    }

    private IReadOnlyList<string> folderOrder = [];
    private (int Start, int End) folderRange;

    private void FolderScroll_ViewChanged(object sender, ScrollViewerViewChangedEventArgs e) => RefreshVisibleFolderRows();

    private void RefreshVisibleFolderRows()
    {
        if (folderPhase != FolderPhase.Open) return;
        var order = dragPreview is { } preview && preview.Parent == folderId ? preview.Order : folderOrder;
        RenderFolderRows(order, FolderScroll.VerticalOffset, animate: false);
    }

    private void RenderFolderRows(IReadOnlyList<string> order, double offset, bool animate, bool force = false)
    {
        int cols = FolderGrid.ColumnDefinitions.Count;
        double rowHeight = FolderRowHeight;
        double viewport = FolderScroll.ViewportHeight > 0 ? FolderScroll.ViewportHeight : 3 * rowHeight;
        int start = Math.Min(order.Count, Math.Max(0, (int)Math.Floor(offset / rowHeight) - 1) * cols);
        int end = Math.Min(order.Count, ((int)Math.Ceiling((offset + viewport) / rowHeight) + 1) * cols);
        if (!force && folderRange == (start, end)) return;
        folderRange = (start, end);
        var visible = start == 0 && end == order.Count ? order : order.Skip(start).Take(end - start).ToArray();
        ReconcileTiles(FolderGrid, visible, cols, true, animate, start);
    }
    private void CommitFolderTitle() => EndFolderTitleEdit(true);
    private void ChangePage(int delta) { if (Searching) return; int old = page; page = Math.Clamp(page + delta, 0, Math.Max(0, (VM.VisibleOrder.Count() - 1) / (columns * rows))); if (page != old) { selection = 0; Render(); Animate(AppGrid, 220, true, true); } }
    private void Wheel(object sender, PointerRoutedEventArgs e) { if (Searching || folderId is not null || dragId is not null) return; long now = Environment.TickCount64; if (now - lastWheel > 260) { lastWheel = now; var p = e.GetCurrentPoint(Root); ChangePage(p.Properties.IsHorizontalMouseWheel ? (p.Properties.MouseWheelDelta > 0 ? 1 : -1) : (p.Properties.MouseWheelDelta < 0 ? 1 : -1)); } e.Handled = true; }
    private void Root_SizeChanged(object sender, SizeChangedEventArgs e) { EndDrag(false); FinishFolderForResize(); int c = Math.Clamp((int)((e.NewSize.Width - 64) / 150), 3, 7), r = Math.Clamp((int)((e.NewSize.Height - 200) / 125), 2, 5); columns = c; rows = r; SizeFolderPanel(); Render(); }
    private void Search_TextChanged(object sender, TextChangedEventArgs e) { if (Searching) { if (VM.Guidance.MarkUsed("search")) VM.SaveGuidance(); } NoteGuidanceActivity(); EndDrag(false); page = 0; selection = 0; Render(); }
    private void Search_CompositionStarted(TextBox sender, TextCompositionStartedEventArgs args) => composing = true;
    private void Search_CompositionEnded(TextBox sender, TextCompositionEndedEventArgs args) { composing = false; compositionEndedAt = Environment.TickCount64; }
    private void Search_KeyDown(object sender, KeyRoutedEventArgs e) { if (composing || Environment.TickCount64 - compositionEndedAt < 100) return; if (e.Key == VirtualKey.Enter && Searching && tiles.Count > 0) { ActivateTile((string)tiles[Math.Clamp(selection, 0, tiles.Count - 1)].Tag); e.Handled = true; } }
    private void Root_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (dragId is not null || pressedTile is not null) { if (e.Key == VirtualKey.Escape) EndDrag(); e.Handled = true; return; }
        if (composing || dialogOpen || e.Handled) return;
        if (editingFolderTitle) { if (e.Key == VirtualKey.Escape) { EndFolderTitleEdit(false); e.Handled = true; } return; }
        if (e.Key == VirtualKey.Escape) { if (dragId is not null) EndDrag(); else if (Searching) SearchBox.Text = ""; else if (folderId is not null) BackFolder(); else HideLauncher(); e.Handled = true; }
        else if (e.Key is VirtualKey.PageDown or VirtualKey.PageUp && folderId is null) { ChangePage(e.Key == VirtualKey.PageDown ? 1 : -1); e.Handled = true; }
        else if (folderId is null && e.Key is VirtualKey.Down or VirtualKey.Up or VirtualKey.Left or VirtualKey.Right)
        {
            if (ReferenceEquals(FocusManager.GetFocusedElement(Root.XamlRoot), SearchBox) && e.Key is VirtualKey.Left or VirtualKey.Right) return;
            if (tiles.Count == 0) return;
            var focused = FocusManager.GetFocusedElement(Root.XamlRoot);
            int current = tiles.FindIndex(b => ReferenceEquals(b, focused));
            selection = current < 0 ? 0 : Math.Clamp(current + (e.Key == VirtualKey.Down ? columns : e.Key == VirtualKey.Up ? -columns : e.Key == VirtualKey.Left ? -1 : 1), 0, tiles.Count - 1);
            tiles[selection].Focus(FocusState.Keyboard); e.Handled = true;
        }
        else if (folderId is null && e.Key >= VirtualKey.A && e.Key <= VirtualKey.Z && !ReferenceEquals(FocusManager.GetFocusedElement(Root.XamlRoot), SearchBox)) { SearchBox.Focus(FocusState.Keyboard); SearchBox.Text += ((char)e.Key).ToString().ToLowerInvariant(); SearchBox.SelectionStart = SearchBox.Text.Length; e.Handled = true; }
    }
    private void Background_Tapped(object sender, TappedRoutedEventArgs e)
    {
        if (Environment.TickCount64 < suppressClickUntil || dragId is not null) return;
        for (var element = e.OriginalSource as DependencyObject; element is not null && !ReferenceEquals(element, Root); element = VisualTreeHelper.GetParent(element))
            if (element is Button or TextBox or ScrollBar) return;
        HideLauncher();
    }
    private void FolderOutside_Tapped(object sender, TappedRoutedEventArgs e)
    {
        if (dragId is null && Environment.TickCount64 >= suppressClickUntil)
        {
            var source = AppGrid.Children.OfType<Button>().FirstOrDefault(b => (string)b.Tag == folderId);
            if (folderPhase == FolderPhase.Closing && source is not null && Inside(ElementBounds(source), e.GetPosition(Root))) OpenFolder(folderId!);
            else CloseFolder();
        }
        e.Handled = true;
    }
    private void FolderPanel_Tapped(object sender, TappedRoutedEventArgs e) => e.Handled = true;
    private void FolderTitle_LostFocus(object sender, RoutedEventArgs e) => DeferFolderTitleCommit();
    private void BackFolder() => CloseFolder();
    private void CloseFolder_Click(object sender, RoutedEventArgs e) => CloseFolder();
    private async void Add_Click(object sender, RoutedEventArgs e) => await AddApplicationAsync();
    public void OpenSettings() => OpenSettingsPage("General");
    internal void OpenSettingsPage(string pageName) { HideLauncher(); if (settings is null) { settings = new SettingsWindow(this); settings.Closed += (_, _) => settings = null; } settings.SelectPage(pageName); settings.Activate(); }
}
