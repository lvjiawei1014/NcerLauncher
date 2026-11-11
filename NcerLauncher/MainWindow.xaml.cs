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
using Windows.ApplicationModel.DataTransfer;
using Windows.System;
using Windows.UI.ViewManagement;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace NcerLauncher;

public sealed partial class MainWindow : Window
{
    public LauncherViewModel VM { get; } = new();
    private readonly nint hwnd;
    private readonly ShellIntegration shell;
    private readonly UISettings ui = new();
    private readonly AccessibilitySettings accessibility = new();
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer refreshTimer;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer edgeTimer;
    private SettingsWindow? settings;
    private int page, columns = 7, rows = 5, selection, edgeDirection, visibilityGeneration;
    private bool composing, dialogOpen, exiting, hiding, loaded;
    private readonly bool keepOpenForDiagnostics = Environment.GetCommandLineArgs().Any(a => a is "--keep-open" or "--benchmark-reopen");
    private long compositionEndedAt;
    private string? folderId, dragId, hoverTarget;
    private DateTime hoverStarted;
    private List<Button> tiles = [];
    private long lastWheel;
    private bool Searching => !string.IsNullOrWhiteSpace(SearchBox.Text);
    public MainWindow()
    {
        InitializeComponent();
        hwnd = WindowNative.GetWindowHandle(this);
        AppWindow.Title = "NcerLauncher";
        AppWindow.IsShownInSwitchers = false;
        var presenter = OverlappedPresenter.Create();
        presenter.SetBorderAndTitleBar(false, false); presenter.IsResizable = false;
        AppWindow.SetPresenter(presenter);
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"));
        shell = new(hwnd);
        shell.Toggle += () => { if (Native.IsWindowVisible(hwnd)) HideLauncher(); else ShowLauncher(); };
        shell.Open += ShowLauncher; shell.Settings += OpenSettings;
        shell.Refresh += async () => await VM.RefreshAsync(); shell.Exit += ExitApp;
        shell.DisplayChanged += () => DispatcherQueue.TryEnqueue(() => { if (Native.IsWindowVisible(hwnd)) PositionWindow(); });
        ApplyHotkey();
        VM.Changed += () => { if (loaded) Render(); };
        VM.PropertyChanged += (_, _) => StatusText.Text = VM.Status;
        Root.Loaded += async (_, _) => { loaded = true; ApplyAppearance(); Render(); await VM.RefreshAsync(); await RunReopenBenchmarkAsync(); };
        Root.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler(Wheel), true);
        Activated += (_, e) => { if (e.WindowActivationState == WindowActivationState.Deactivated && !keepOpenForDiagnostics && !dialogOpen && dragId is null && !hiding) HideLauncher(); };
        AppWindow.Closing += (_, e) => { if (!exiting) { e.Cancel = true; HideLauncher(); } };
        ui.ColorValuesChanged += (_, _) => DispatcherQueue.TryEnqueue(ApplyAppearance);
        shell.AppearanceChanged += () => DispatcherQueue.TryEnqueue(ApplyAppearance);
        refreshTimer = DispatcherQueue.CreateTimer(); refreshTimer.Interval = TimeSpan.FromMinutes(2);
        refreshTimer.Tick += async (_, _) => { if (!Native.IsWindowVisible(hwnd) && !dialogOpen && dragId is null) await VM.RefreshAsync(); }; refreshTimer.Start();
        edgeTimer = DispatcherQueue.CreateTimer(); edgeTimer.Interval = TimeSpan.FromMilliseconds(600);
        edgeTimer.Tick += (_, _) => { if (dragId is not null && edgeDirection != 0) { CloseFolder(); ChangePage(edgeDirection); } };
    }
    public bool ApplyHotkey()
    {
        bool ok = shell.SetHotkey(VM.State.HotkeyModifiers, VM.State.HotkeyKey);
        if (!ok) VM.Report("快捷键已被占用，请在设置中更换；仍可通过托盘打开。");
        return ok;
    }
    private void PositionWindow()
    {
        Native.GetCursorPos(out var point);
        var monitor = Native.MonitorFromPoint(point, 2);
        var info = new Native.MONITORINFO { Size = (uint)System.Runtime.InteropServices.Marshal.SizeOf<Native.MONITORINFO>() };
        Native.GetMonitorInfo(monitor, ref info);
        var r = info.Monitor;
        Native.SetWindowPos(hwnd, (nint)(-1), r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top, 0x10);
    }
    public async void ShowLauncher()
    {
        ++visibilityGeneration; hiding = false; page = 0; selection = 0;
        SearchBox.Text = ""; CloseFolder(); PositionWindow(); ApplyAppearance();
        Native.ShowWindow(hwnd, 5); Activate(); Native.SetForegroundWindow(hwnd);
        Render(); SearchBox.Focus(FocusState.Programmatic); Animate(Surface, 180, true);
        Native.GetCursorPos(out var point);
        int generation = visibilityGeneration;
        wallpaperLookupCount++;
        var path = await VM.Images.WallpaperAsync(point.X, point.Y);
        if (generation == visibilityGeneration && path is not null) Wallpaper.Source = new BitmapImage(new Uri(path));
        ApplyAppearance();
    }
    public async void HideLauncher()
    {
        if (hiding || !Native.IsWindowVisible(hwnd)) return;
        hiding = true; int generation = ++visibilityGeneration;
        if (ui.AnimationsEnabled) { Animate(Surface, 140, false); await Task.Delay(140); }
        if (generation != visibilityGeneration) return;
        Native.ShowWindow(hwnd, 0); hiding = false;
    }
    public void ExitApp()
    {
        exiting = true; refreshTimer.Stop(); edgeTimer.Stop(); VM.Save(); shell.Dispose();
        settings?.Close(); Close(); Application.Current.Exit();
    }
    public void ApplyAppearance()
    {
        Root.RequestedTheme = VM.State.Theme switch { "Light" => ElementTheme.Light, "Dark" => ElementTheme.Dark, _ => ElementTheme.Default };
        bool light = Root.ActualTheme == ElementTheme.Light;
        bool opaque = accessibility.HighContrast || !ui.AdvancedEffectsEnabled;
        Wallpaper.Visibility = opaque ? Visibility.Collapsed : Visibility.Visible;
        Tint.Background = accessibility.HighContrast ? (Brush)Application.Current.Resources["SolidBackgroundFillColorBaseBrush"] : new SolidColorBrush(Windows.UI.Color.FromArgb(opaque ? (byte)255 : (byte)(light ? 120 : 105), light ? (byte)235 : (byte)8, light ? (byte)240 : (byte)15, light ? (byte)248 : (byte)28));
        StatusText.Foreground = new SolidColorBrush(light ? Colors.Black : Colors.White);
        Render();
    }
    private void Animate(UIElement element, int milliseconds, bool appearing, bool slide = false)
    {
        var visual = ElementCompositionPreview.GetElementVisual(element);
        visual.StopAnimation("Opacity"); visual.StopAnimation("Scale"); visual.StopAnimation("Offset");
        visual.Opacity = 1; visual.Scale = Vector3.One; visual.Offset = Vector3.Zero;
        if (!ui.AnimationsEnabled) return;
        var opacity = visual.Compositor.CreateScalarKeyFrameAnimation(); opacity.InsertKeyFrame(0, appearing ? 0 : 1); opacity.InsertKeyFrame(1, appearing ? 1 : 0); opacity.Duration = TimeSpan.FromMilliseconds(milliseconds); visual.StartAnimation("Opacity", opacity);
        if (appearing)
        {
            var motion = visual.Compositor.CreateVector3KeyFrameAnimation(); motion.Duration = opacity.Duration;
            if (slide) { motion.InsertKeyFrame(0, new Vector3(40, 0, 0)); motion.InsertKeyFrame(1, Vector3.Zero); visual.StartAnimation("Offset", motion); }
            else { visual.CenterPoint = new Vector3((float)element.ActualSize.X / 2, (float)element.ActualSize.Y / 2, 0); motion.InsertKeyFrame(0, new Vector3(.96f, .96f, 1)); motion.InsertKeyFrame(1, Vector3.One); visual.StartAnimation("Scale", motion); }
        }
    }
    private void Render()
    {
        if (!loaded) return;
        renderRebuildCount++;
        AppGrid.Width = Math.Min(1200, Math.Max(400, Root.ActualWidth - 96));
        AppGrid.HorizontalAlignment = HorizontalAlignment.Center;
        var all = Searching ? VM.Search.SearchWithPaths(SearchBox.Text).Select(a => a.App.Id).ToList() : VM.VisibleOrder.ToList();
        int capacity = columns * rows;
        int count = Math.Max(1, (all.Count + capacity - 1) / capacity);
        page = Math.Clamp(page, 0, count - 1);
        var displayed = Searching ? all : all.Skip(page * capacity).Take(capacity).ToList();
        AppGrid.Children.Clear(); AppGrid.RowDefinitions.Clear(); AppGrid.ColumnDefinitions.Clear(); tiles = [];
        for (int i = 0; i < columns; i++) AppGrid.ColumnDefinitions.Add(new ColumnDefinition());
        int displayRows = Searching ? Math.Max(1, (displayed.Count + columns - 1) / columns) : rows;
        for (int i = 0; i < displayRows; i++) AppGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(Math.Clamp((Root.ActualHeight - 210) / rows, 120, 156)) });
        for (int i = 0; i < displayed.Count; i++)
        {
            var tile = CreateTile(displayed[i], false); Grid.SetRow(tile, i / columns); Grid.SetColumn(tile, i % columns); AppGrid.Children.Add(tile); tiles.Add(tile);
        }
        AppScroll.VerticalScrollBarVisibility = Searching ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        AppScroll.VerticalScrollMode = Searching ? ScrollMode.Enabled : ScrollMode.Disabled;
        EmptyState.Visibility = displayed.Count == 0 && !VM.IsRefreshing ? Visibility.Visible : Visibility.Collapsed;
        Pages.Children.Clear(); Pages.Visibility = Searching ? Visibility.Collapsed : Visibility.Visible;
        for (int i = 0; i < count; i++)
        {
            int target = i;
            var dot = new Button { Content = "●", FontSize = 10, Padding = new Thickness(4), MinWidth = 24, MinHeight = 28, Background = new SolidColorBrush(Colors.Transparent), BorderThickness = new Thickness(0), Opacity = page == i ? 1 : .35 };
            AutomationProperties.SetName(dot, $"第 {i + 1} 页，共 {count} 页"); dot.Click += (_, _) => { page = target; selection = 0; Render(); Animate(AppGrid, 220, true, true); }; Pages.Children.Add(dot);
        }
        StatusText.Text = VM.Status;
        if (folderId is not null) RenderFolder();
    }
    private Button CreateTile(string id, bool inFolder)
    {
        var panel = new StackPanel { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        int size = VM.State.IconSize;
        panel.Children.Add(CreateIcon(id, size));
        var text = new TextBlock { Text = VM.Name(id), FontSize = 14, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis, Width = 120 };
        panel.Children.Add(text);
        if (Searching && VM.FolderName(id) is { Length: > 0 } name) { var path = new TextBlock { Text = name, FontSize = 11, Opacity = .6, TextAlignment = TextAlignment.Center, MaxWidth = 120, TextTrimming = TextTrimming.CharacterEllipsis }; ToolTipService.SetToolTip(path, name); panel.Children.Add(path); }
        var button = new Button { Content = panel, Tag = id, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Width = 140, Padding = new Thickness(7), Background = new SolidColorBrush(Colors.Transparent), BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(14), CanDrag = !Searching, AllowDrop = !Searching };
        ToolTipService.SetToolTip(button, VM.Name(id)); AutomationProperties.SetName(button, VM.Name(id));
        button.Click += (_, _) => ActivateTile(id);
        button.ContextFlyout = BuildMenu(id);
        button.DragStarting += (_, e) => { dragId = id; hoverTarget = null; e.Data.SetText(id); e.Data.RequestedOperation = DataPackageOperation.Move; };
        button.DropCompleted += (_, _) => EndDrag();
        button.DragOver += (_, e) =>
        {
            if (dragId is null || dragId == id || Searching) return;
            edgeDirection = 0; edgeTimer.Stop();
            e.AcceptedOperation = DataPackageOperation.Move; e.Handled = true;
            var point = e.GetPosition(button);
            bool center = point.X > 35 && point.X < 105 && (VM.Folder(id) is not null ? VM.Layout.CanMove(dragId, id) : VM.Folder(dragId) is null);
            if (!center) { hoverTarget = null; button.BorderThickness = new Thickness(0); return; }
            if (hoverTarget != id) { hoverTarget = id; hoverStarted = DateTime.UtcNow; }
            bool group = VM.Folder(id) is not null || (DateTime.UtcNow - hoverStarted).TotalMilliseconds >= 600;
            button.BorderThickness = new Thickness(group ? 2 : 0);
            e.DragUIOverride.Caption = group ? "放入文件夹" : "拖动排序";
        };
        button.DragLeave += (_, _) => button.BorderThickness = new Thickness(0);
        button.Drop += (_, e) =>
        {
            if (dragId is null || dragId == id || Searching) return;
            e.Handled = true;
            var source = dragId;
            bool group = hoverTarget == id && (VM.Folder(id) is not null ? VM.Layout.CanMove(source, id) : VM.Folder(source) is null && (DateTime.UtcNow - hoverStarted).TotalMilliseconds >= 600);
            if (group) VM.Layout.Group(source, id);
            else if (inFolder && folderId is not null) VM.Layout.MoveInto(source, folderId, id);
            else VM.Layout.Move(source, id);
            EndDrag(); VM.Save();
        };
        return button;
    }
    private Controls.AppIcon CreateIcon(string id, double size, bool miniature = false)
    {
        iconCreateCount++;
        var icon = new Controls.AppIcon(size);
        if (VM.Folder(id) is { } folder)
        {
            if (miniature) { icon.SetFolderGlyph(); return icon; }
            var preview = new Grid { ColumnSpacing = 2, RowSpacing = 2 };
            for (int i = 0; i < 3; i++) { preview.ColumnDefinitions.Add(new()); preview.RowDefinitions.Add(new()); }
            int index = 0;
            foreach (string child in folder.Children.Where(VM.IsVisible).Take(9))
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
        var path = await VM.Images.IconAsync(app);
        if (path is not null) { imageDecodeCount++; icon.SetImage(path); }
    }
    private void ActivateTile(string id)
    {
        if (VM.Folder(id) is not null) { CommitFolderTitle(); folderId = id; RenderFolder(); FolderOverlay.Visibility = Visibility.Visible; Animate(FolderPanel, 180, true); FolderTitle.Focus(FocusState.Programmatic); }
        else if (VM.Launch(id)) HideLauncher();
    }
    private MenuFlyout BuildMenu(string id)
    {
        var menu = new MenuFlyout();
        void Item(string label, Action action) { var item = new MenuFlyoutItem { Text = label }; item.Click += (_, _) => action(); menu.Items.Add(item); }
        Item("打开", () => ActivateTile(id)); Item("重命名", () => Rename(id));
        Item("移动到文件夹…", () => ChooseDestination(id));
        Item("新建文件夹…", () => CreateFolder(id));
        if (VM.Layout.Parent(id) is not null) Item("移回主界面", () => { VM.Layout.Move(id); VM.Save(); });
        if (VM.Folder(id) is null)
        {
            Item("隐藏应用", () => { VM.State.Hidden.Add(id); VM.Save(); });
            if (VM.Find(id)?.Location is { } location) Item("打开文件位置", () => { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe") { Arguments = "/select,\"" + location + "\"", UseShellExecute = true }); } catch (Exception ex) { VM.Report(ex.Message); } });
        }
        Item("移到最前", () => { VM.Layout.MoveInto(id, VM.Layout.Parent(id), VM.Layout.Children(VM.Layout.Parent(id)).FirstOrDefault()); VM.Save(); });
        Item("移到最后", () => { VM.Layout.MoveInto(id, VM.Layout.Parent(id)); VM.Save(); });
        menu.Opened += (_, _) => dialogOpen = true; menu.Closed += (_, _) => dialogOpen = false;
        return menu;
    }
    private async void Rename(string id)
    {
        var name = await Prompt("重命名", VM.Name(id)); if (name is null) return;
        if (VM.Folder(id) is not null) VM.Layout.RenameFolder(id, name); else VM.State.Aliases[id] = name; VM.Save();
    }
    private async void CreateFolder(string id)
    {
        var name = await Prompt("新建文件夹", "新建文件夹"); if (name is null) return;
        VM.Layout.CreateFolder(name, id); VM.Save();
    }
    private async void ChooseDestination(string id)
    {
        dialogOpen = true;
        try
        {
            string? destination = null;
            var path = new TextBlock { TextWrapping = TextWrapping.Wrap };
            var list = new ListView { Height = 280, SelectionMode = ListViewSelectionMode.None, IsItemClickEnabled = true };
            var back = new Button { Content = "返回上一级" };
            var dialog = new ContentDialog { Title = "移动“" + VM.Name(id) + "”", PrimaryButtonText = "移到这里", CloseButtonText = "取消", XamlRoot = Root.XamlRoot, RequestedTheme = Root.ActualTheme };
            void Refresh()
            {
                path.Text = destination is null ? "主界面" : "主界面 / " + string.Join(" / ", VM.Layout.Ancestors(destination).Append(VM.Folder(destination)!).Select(f => f.Name));
                back.IsEnabled = destination is not null;
                list.Items.Clear();
                foreach (var child in VM.Layout.Children(destination)) if (VM.Folder(child) is { } f && VM.Layout.CanMove(id, f.Id)) list.Items.Add(new ListViewItem { Content = "📁  " + f.Name, Tag = f.Id });
                dialog.IsPrimaryButtonEnabled = VM.Layout.CanMove(id, destination);
            }
            back.Click += (_, _) => { destination = destination is null ? null : VM.Layout.Parent(destination); Refresh(); };
            list.ItemClick += (_, e) => { destination = (string)((ListViewItem)e.ClickedItem).Tag; Refresh(); };
            var panel = new StackPanel { Spacing = 12 }; panel.Children.Add(path); panel.Children.Add(back); panel.Children.Add(list); dialog.Content = panel; Refresh();
            if (await dialog.ShowAsync() == ContentDialogResult.Primary) { CommitFolderTitle(); VM.Layout.MoveInto(id, destination); VM.Save(); }
        }
        finally { dialogOpen = false; }
    }
    private async Task<string?> Prompt(string title, string value)
    {
        dialogOpen = true;
        try { var field = new TextBox { Text = value, MaxLength = 60 }; var dialog = new ContentDialog { Title = title, Content = field, PrimaryButtonText = "保存", CloseButtonText = "取消", DefaultButton = ContentDialogButton.Primary, XamlRoot = Root.XamlRoot, RequestedTheme = Root.ActualTheme }; return await dialog.ShowAsync() == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(field.Text) ? field.Text.Trim() : null; }
        finally { dialogOpen = false; }
    }
    public async Task AddApplicationAsync(nint? owner = null)
    {
        dialogOpen = true;
        try { var picker = new FileOpenPicker(); InitializeWithWindow.Initialize(picker, owner ?? hwnd); picker.FileTypeFilter.Add(".exe"); picker.FileTypeFilter.Add(".lnk"); var file = await picker.PickSingleFileAsync(); if (file is not null) await VM.AddAsync(file.Path); }
        catch (Exception ex) { VM.Report("添加失败：" + ex.Message); }
        finally { dialogOpen = false; }
    }
    private void RenderFolder()
    {
        if (folderId is null || VM.Folder(folderId) is not { } folder) { CloseFolder(); return; }
        FolderBreadcrumbs.Children.Clear();
        var home = new Button { Content = "主界面", Background = new SolidColorBrush(Colors.Transparent), BorderThickness = new Thickness(0) }; home.Click += (_, _) => CloseFolder(); FolderBreadcrumbs.Children.Add(home);
        foreach (var ancestor in VM.Layout.Ancestors(folder.Id).Append(folder))
        {
            FolderBreadcrumbs.Children.Add(new TextBlock { Text = "›", VerticalAlignment = VerticalAlignment.Center, Opacity = .5 });
            var crumb = new Button { Content = ancestor.Name, MaxWidth = 160, Background = new SolidColorBrush(Colors.Transparent), BorderThickness = new Thickness(0) };
            ToolTipService.SetToolTip(crumb, ancestor.Name); crumb.Click += (_, _) => ActivateTile(ancestor.Id); FolderBreadcrumbs.Children.Add(crumb);
        }
        FolderTitle.Text = folder.Name; FolderGrid.Children.Clear(); FolderGrid.ColumnDefinitions.Clear(); FolderGrid.RowDefinitions.Clear();
        int folderColumns = Math.Clamp((int)((FolderPanel.Width - 56) / 140), 2, 4);
        for (int i = 0; i < folderColumns; i++) FolderGrid.ColumnDefinitions.Add(new());
        var children = folder.Children.Where(VM.IsVisible).ToList();
        for (int i = 0; i < (children.Count + folderColumns - 1) / folderColumns; i++) FolderGrid.RowDefinitions.Add(new() { Height = new GridLength(140) });
        for (int i = 0; i < children.Count; i++) { var tile = CreateTile(children[i], true); Grid.SetColumn(tile, i % folderColumns); Grid.SetRow(tile, i / folderColumns); FolderGrid.Children.Add(tile); }
    }
    private void CloseFolder() { if (folderId is not null) CommitFolderTitle(); folderId = null; FolderOverlay.Visibility = Visibility.Collapsed; }
    private void CommitFolderTitle() { if (folderId is not null && VM.Folder(folderId) is { } f && !string.IsNullOrWhiteSpace(FolderTitle.Text) && f.Name != FolderTitle.Text.Trim()) { VM.Layout.RenameFolder(f.Id, FolderTitle.Text.Trim()); VM.Save(); } }
    private void ChangePage(int delta) { if (Searching) return; int old = page; page = Math.Clamp(page + delta, 0, Math.Max(0, (VM.VisibleOrder.Count() - 1) / (columns * rows))); if (page != old) { selection = 0; Render(); Animate(AppGrid, 220, true, true); } }
    private void Wheel(object sender, PointerRoutedEventArgs e) { if (Searching || folderId is not null) return; long now = Environment.TickCount64; if (now - lastWheel > 260) { lastWheel = now; var p = e.GetCurrentPoint(Root); ChangePage(p.Properties.IsHorizontalMouseWheel ? (p.Properties.MouseWheelDelta > 0 ? 1 : -1) : (p.Properties.MouseWheelDelta < 0 ? 1 : -1)); } e.Handled = true; }
    private void Root_SizeChanged(object sender, SizeChangedEventArgs e) { int c = Math.Clamp((int)((e.NewSize.Width - 64) / 150), 3, 7), r = Math.Clamp((int)((e.NewSize.Height - 200) / 125), 2, 5); columns = c; rows = r; FolderPanel.Width = Math.Min(640, Math.Max(320, e.NewSize.Width - 48)); FolderPanel.MaxHeight = Math.Max(240, e.NewSize.Height - 80); Render(); }
    private void Search_TextChanged(object sender, TextChangedEventArgs e) { page = 0; selection = 0; Render(); }
    private void Search_CompositionStarted(TextBox sender, TextCompositionStartedEventArgs args) => composing = true;
    private void Search_CompositionEnded(TextBox sender, TextCompositionEndedEventArgs args) { composing = false; compositionEndedAt = Environment.TickCount64; }
    private void Search_KeyDown(object sender, KeyRoutedEventArgs e) { if (composing || Environment.TickCount64 - compositionEndedAt < 100) return; if (e.Key == VirtualKey.Enter && Searching && tiles.Count > 0) { ActivateTile((string)tiles[Math.Clamp(selection, 0, tiles.Count - 1)].Tag); e.Handled = true; } }
    private void Root_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (composing || dialogOpen) return;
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
        for (var element = e.OriginalSource as DependencyObject; element is not null && !ReferenceEquals(element, Root); element = VisualTreeHelper.GetParent(element))
            if (element is Button or TextBox or ScrollBar) return;
        HideLauncher();
    }
    private void FolderOutside_Tapped(object sender, TappedRoutedEventArgs e) { CloseFolder(); e.Handled = true; }
    private void FolderPanel_Tapped(object sender, TappedRoutedEventArgs e) => e.Handled = true;
    private void FolderTitle_LostFocus(object sender, RoutedEventArgs e) => CommitFolderTitle();
    private void BackFolder() { if (folderId is not null && VM.Layout.Parent(folderId) is { } parent) ActivateTile(parent); else CloseFolder(); }
    private void FolderBack_Click(object sender, RoutedEventArgs e) => BackFolder();
    private void CloseFolder_Click(object sender, RoutedEventArgs e) => CloseFolder();
    private async void Add_Click(object sender, RoutedEventArgs e) => await AddApplicationAsync();
    private void Settings_Click(object sender, RoutedEventArgs e) => OpenSettings();
    public void OpenSettings() { HideLauncher(); if (settings is null) { settings = new SettingsWindow(this); settings.Closed += (_, _) => settings = null; } settings.Activate(); }
    private void Root_DragOver(object sender, DragEventArgs e)
    {
        if (Searching || dragId is null) return;
        e.AcceptedOperation = DataPackageOperation.Move;
        var point = e.GetPosition(Root); int next = point.X < 70 ? -1 : point.X > Root.ActualWidth - 70 ? 1 : 0;
        if (next != edgeDirection) { edgeDirection = next; edgeTimer.Stop(); if (next != 0) edgeTimer.Start(); }
    }
    private void Root_Drop(object sender, DragEventArgs e) { if (dragId is null || Searching) return; VM.Layout.Move(dragId); EndDrag(); VM.Save(); e.Handled = true; }
    private void EndDrag() { dragId = null; hoverTarget = null; edgeDirection = 0; edgeTimer.Stop(); }
}
