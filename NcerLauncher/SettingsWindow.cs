using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Win32;
using NcerLauncher.Services;
using WinRT.Interop;

namespace NcerLauncher;
public sealed partial class SettingsWindow : Window
{
    private readonly MainWindow owner;
    private readonly StackPanel body = new() { Spacing = 20, Margin = new Thickness(32), MaxWidth = 720, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly NavigationView navigation = new() { PaneDisplayMode = NavigationViewPaneDisplayMode.Left, IsBackButtonVisible = NavigationViewBackButtonVisible.Collapsed, IsSettingsVisible = false, OpenPaneLength = 180 };
    private readonly TextBlock notice = new() { TextWrapping = TextWrapping.Wrap, FontSize = 13, Opacity = .7 };
    private ComboBox? backgroundModeChoice;
    private Slider? tintOpacityChoice;
    public SettingsWindow(MainWindow main)
    {
        owner = main; Title = "NcerLauncher · 设置";
        ApplySettingsTheme();
        var work = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
        double scale = Native.GetDpiForWindow(WindowNative.GetWindowHandle(this)) / 96.0;
        int width = Math.Min((int)(900 * scale), work.Width - 48), height = Math.Min((int)(680 * scale), work.Height - 48);
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(work.X + (work.Width - width) / 2, work.Y + (work.Height - height) / 2, width, height));
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"));
        foreach (var (title, glyph) in new[] { ("常规", Symbol.Setting), ("外观", Symbol.Pictures), ("应用管理", Symbol.AllApps), ("使用指南", Symbol.Help) }) navigation.MenuItems.Add(new NavigationViewItem { Content = title, Icon = new SymbolIcon(glyph) });
        navigation.FooterMenuItems.Add(new NavigationViewItem { Content = "关于", Icon = new SymbolIcon(Symbol.Help) });
        navigation.Content = new ScrollViewer { Content = body, HorizontalContentAlignment = HorizontalAlignment.Stretch, HorizontalScrollMode = ScrollMode.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        navigation.SelectionChanged += (_, _) => Render();
        Content = navigation;
        SystemBackdrop = new MicaBackdrop();
        navigation.SelectedItem = navigation.MenuItems[0];
        owner.VM.Changed += OnChanged;
        owner.TaskbarEntryChanged += UpdateTaskbarEntry;
        owner.BackgroundModeChanged += SyncBackgroundMode;
        Closed += (_, _) => { owner.VM.Changed -= OnChanged; owner.TaskbarEntryChanged -= UpdateTaskbarEntry; owner.BackgroundModeChanged -= SyncBackgroundMode; };
    }
    internal void SelectPage(string name)
    {
        navigation.SelectedItem = navigation.MenuItems.OfType<NavigationViewItem>().FirstOrDefault(item => (string)item.Content == name) ?? navigation.MenuItems[0];
    }
    private void OnChanged() { if (navigation.SelectedItem == navigation.MenuItems[2]) Render(); }
    private void ApplySettingsTheme()
    {
        navigation.RequestedTheme = owner.VM.State.Theme switch
        {
            "Light" => ElementTheme.Light,
            "Dark" => ElementTheme.Dark,
            _ => ElementTheme.Default
        };
    }
    private void SyncBackgroundMode()
    {
        if (backgroundModeChoice is not null)
            backgroundModeChoice.SelectedItem = MainWindow.BackgroundOptions.First(option => option.Mode == owner.VM.State.BackgroundMode).Label;
        if (tintOpacityChoice is not null)
            tintOpacityChoice.IsEnabled = owner.VM.State.HideWallpaper;
    }
    private void Heading(string title, string description) { body.Children.Add(new TextBlock { Text = title, FontSize = 28, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold }); body.Children.Add(new TextBlock { Text = description, TextWrapping = TextWrapping.Wrap, Opacity = .65 }); }
    private static Button Button(string text, Action action) { var b = new Button { Content = text }; b.Click += (_, _) => action(); return b; }
    private void Render()
    {
        backgroundModeChoice = null;
        tintOpacityChoice = null;
        body.Children.Clear();
        if (navigation.SelectedItem == navigation.MenuItems[0])
        {
            Heading("常规", "随时打开你的应用，保持桌面简洁。");
            var startup = new ToggleSwitch { Header = "登录 Windows 时启动", IsOn = owner.VM.State.StartWithWindows };
            startup.Toggled += (_, _) =>
            {
                try { using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"); if (startup.IsOn) key.SetValue("NcerLauncher", "\"" + Environment.ProcessPath + "\" --background"); else key.DeleteValue("NcerLauncher", false); owner.VM.State.StartWithWindows = startup.IsOn; owner.VM.Save(); }
                catch (Exception ex) { notice.Text = "无法修改开机启动：" + ex.Message; }
            };
            body.Children.Add(startup);
            AddTaskbarEntrySettings();
            body.Children.Add(new TextBlock { Text = "呼出快捷键", FontSize = 17 });
            var modifiers = new ComboBox { Header = "组合键", ItemsSource = new[] { "Ctrl + Alt", "Ctrl + Shift", "Alt + Shift", "Alt" }, SelectedIndex = owner.VM.State.HotkeyModifiers == 1 ? 3 : owner.VM.State.HotkeyModifiers == 6 ? 1 : owner.VM.State.HotkeyModifiers == 5 ? 2 : 0, Width = 220 };
            var keys = new[] { "Space" }.Concat(Enumerable.Range(1, 11).Select(i => "F" + i)).Concat(Enumerable.Range('A', 26).Select(i => ((char)i).ToString())).ToList();
            string current = owner.VM.State.HotkeyKey == 32 ? "Space" : owner.VM.State.HotkeyKey >= 112 ? "F" + (owner.VM.State.HotkeyKey - 111) : ((char)owner.VM.State.HotkeyKey).ToString();
            var keyChoice = new ComboBox { Header = "按键", ItemsSource = keys, SelectedItem = current, Width = 220 };
            body.Children.Add(modifiers); body.Children.Add(keyChoice);
            body.Children.Add(Button("保存快捷键", () =>
            {
                var oldModifiers = owner.VM.State.HotkeyModifiers; var oldKey = owner.VM.State.HotkeyKey;
                string value = (string)(keyChoice.SelectedItem ?? "Space");
                owner.VM.State.HotkeyModifiers = modifiers.SelectedIndex == 3 ? 1u : modifiers.SelectedIndex == 1 ? 6u : modifiers.SelectedIndex == 2 ? 5u : 3u;
                owner.VM.State.HotkeyKey = value == "Space" ? 32u : value.Length > 1 && value.StartsWith('F') ? 111u + uint.Parse(value[1..]) : value[0];
                if (owner.ApplyHotkey()) { owner.VM.Save(); notice.Text = "快捷键已保存。"; }
                else { owner.VM.State.HotkeyModifiers = oldModifiers; owner.VM.State.HotkeyKey = oldKey; owner.ApplyHotkey(); notice.Text = "该快捷键已被占用，已恢复之前的设置。"; }
            }));
            body.Children.Add(new TextBlock { Text = "启动器会常驻托盘。按 Esc 或点击空白处收起。", TextWrapping = TextWrapping.Wrap, Opacity = .65 });
        }
        else if (navigation.SelectedItem == navigation.MenuItems[1])
        {
            Heading("外观", "经典启动台布局，适应你的桌面。");
            var theme = new ComboBox { Header = "主题", ItemsSource = new[] { "跟随系统", "浅色", "深色" }, SelectedIndex = owner.VM.State.Theme == "Light" ? 1 : owner.VM.State.Theme == "Dark" ? 2 : 0, Width = 220 };
            theme.SelectionChanged += (_, _) =>
            {
                owner.VM.State.Theme = theme.SelectedIndex == 1 ? "Light" : theme.SelectedIndex == 2 ? "Dark" : "Default";
                owner.VM.Save();
                owner.ApplyAppearance();
                ApplySettingsTheme();
            };
            body.Children.Add(theme);
            var displayMode = new ComboBox { Header = "显示模式", ItemsSource = new[] { "全屏", "窗口" }, SelectedIndex = owner.VM.State.WindowedMode ? 1 : 0, Width = 220 };
            displayMode.SelectionChanged += (_, _) => owner.SetWindowedMode(displayMode.SelectedIndex == 1);
            body.Children.Add(displayMode);
            var modeChoice = new ComboBox { Header = "背景显示", ItemsSource = MainWindow.BackgroundOptions.Select(option => option.Label).ToArray(), Width = 220 };
            backgroundModeChoice = modeChoice;
            SyncBackgroundMode();
            modeChoice.SelectionChanged += (_, _) =>
            {
                if (ReferenceEquals(backgroundModeChoice, modeChoice) && modeChoice.SelectedIndex >= 0)
                    owner.SetBackgroundMode(MainWindow.BackgroundOptions[modeChoice.SelectedIndex].Mode);
            };
            body.Children.Add(modeChoice);
            int tintOpacity = owner.VM.State.TranslucentTintOpacity;
            var tint = new Slider
            {
                Header = $"背景遮色不透明度（{tintOpacity}%）", Minimum = 0, Maximum = 100, StepFrequency = 1,
                Value = tintOpacity, Width = 320, HorizontalAlignment = HorizontalAlignment.Left,
                IsEnabled = owner.VM.State.HideWallpaper
            };
            AutomationProperties.SetName(tint, "背景遮色不透明度");
            tintOpacityChoice = tint;
            tint.ValueChanged += (_, args) =>
            {
                int percent = (int)Math.Round(args.NewValue);
                tint.Header = $"背景遮色不透明度（{percent}%）";
                owner.SetTranslucentTintOpacity(percent);
            };
            body.Children.Add(tint);
            var iconBackground = new ToggleSwitch { Header = "显示应用图标圆角背景", IsOn = owner.VM.State.ShowIconBackground };
            iconBackground.Toggled += (_, _) => { owner.VM.State.ShowIconBackground = iconBackground.IsOn; owner.VM.Save(); };
            body.Children.Add(iconBackground);
            var size = new Slider { Header = "图标大小", Minimum = 56, Maximum = 96, StepFrequency = 8, Value = owner.VM.State.IconSize, Width = 320, HorizontalAlignment = HorizontalAlignment.Left };
            size.ValueChanged += (_, _) => { owner.VM.State.IconSize = (int)size.Value; owner.VM.Save(); }; body.Children.Add(size);
            var nameSize = new Slider { Header = "应用和文件夹名称字体大小", Minimum = 10, Maximum = 24, StepFrequency = 1, Value = owner.VM.State.NameFontSize, Width = 320, HorizontalAlignment = HorizontalAlignment.Left };
            nameSize.ValueChanged += (_, _) => { owner.VM.State.NameFontSize = (int)nameSize.Value; owner.VM.Save(); }; body.Children.Add(nameSize);
            body.Children.Add(new TextBlock { Text = "半透明背景可透出启动器后方的桌面和窗口。系统关闭透明效果或使用高对比度时，背景显示为纯色。文件夹展开时，后方整个主界面会模糊。", TextWrapping = TextWrapping.Wrap, Opacity = .65 });
        }
        else if (navigation.SelectedItem == navigation.MenuItems[2])
        {
            Heading("应用管理", $"已发现 {owner.VM.Apps.Count} 个应用。隐藏仅影响浏览入口，应用仍可搜索和启动。");
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            actions.Children.Add(Button("添加应用", async () => await owner.AddApplicationAsync(WindowNative.GetWindowHandle(this))));
            actions.Children.Add(Button("刷新列表", async () => { await owner.VM.RefreshAsync(); notice.Text = owner.VM.Status; })); body.Children.Add(actions);
            body.Children.Add(new TextBlock { Text = "应用排序", FontSize = 18 });
            var sort = new ComboBox { Header = "默认排序方式", ItemsSource = new[] { "智能排序", "手动排序" }, SelectedIndex = owner.VM.State.SmartSortDefault ? 0 : 1, Width = 220 };
            sort.SelectionChanged += (_, _) => { owner.VM.State.SmartSortDefault = sort.SelectedIndex == 0; owner.VM.Save(); };
            body.Children.Add(sort);
            body.Children.Add(new TextBlock { Text = "仅影响未单独设置排序方式的目录。拖拽调整顺序后，该目录使用手动排序；右键菜单可恢复智能排序。", TextWrapping = TextWrapping.Wrap, Opacity = .65 });
            var expire = new ToggleSwitch { Header = "长期未用时自动取消置顶", IsOn = owner.VM.State.ExpireUnusedPins };
            expire.Toggled += (_, _) => { owner.VM.State.ExpireUnusedPins = expire.IsOn; owner.VM.Save(); };
            body.Children.Add(expire);
            int[] days = [14, 30, 60, 90];
            var expiryDays = new ComboBox { Header = "未使用期限", ItemsSource = days.Select(d => d + " 天").ToArray(), SelectedIndex = Array.IndexOf(days, owner.VM.State.PinExpiryDays), IsEnabled = owner.VM.State.ExpireUnusedPins, Width = 220 };
            expiryDays.SelectionChanged += (_, _) => { if (expiryDays.SelectedIndex >= 0) { owner.VM.State.PinExpiryDays = days[expiryDays.SelectedIndex]; owner.VM.Save(); } };
            body.Children.Add(expiryDays);
            body.Children.Add(new TextBlock { Text = "仅统计从启动器打开的记录，保存在本机。取消置顶后，再次使用会提高排序权重，但不会自动恢复置顶。", TextWrapping = TextWrapping.Wrap, Opacity = .65 });
            if (owner.VM.Usage.LastError is { } usageError) body.Children.Add(new TextBlock { Text = usageError, TextWrapping = TextWrapping.Wrap, Opacity = .65 });
            body.Children.Add(new TextBlock { Text = "已隐藏", FontSize = 18 });
            foreach (var id in owner.VM.State.Hidden.Where(id => owner.VM.Find(id) is not null || owner.VM.Folder(id) is not null).ToArray())
            {
                var row = new Grid(); row.ColumnDefinitions.Add(new()); row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
                row.Children.Add(new TextBlock { Text = (owner.VM.Folder(id) is null ? "应用 · " : "文件夹 · ") + owner.VM.Name(id), VerticalAlignment = VerticalAlignment.Center });
                var restore = Button("恢复显示", () => { owner.VM.SetHidden(id, false); }); Grid.SetColumn(restore, 1); row.Children.Add(restore); body.Children.Add(row);
            }
            if (owner.VM.State.Hidden.Count == 0) body.Children.Add(new TextBlock { Text = "没有隐藏的应用或文件夹", Opacity = .6 });
        }
        else if (navigation.SelectedItem == navigation.MenuItems[3]) RenderGuide();
        else RenderAbout();
        body.Children.Add(notice);
    }

    private void RenderAbout()
    {
        Heading("关于", "随时打开应用，让桌面保持简洁。");
        body.Children.Add(new Image
        {
            Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.png"))),
            Width = 96, Height = 96, HorizontalAlignment = HorizontalAlignment.Left
        });
        body.Children.Add(new TextBlock { Text = "NcerLauncher", FontSize = 24, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        var version = typeof(App).Assembly.GetName().Version;
        body.Children.Add(new TextBlock { Text = $"版本 {version?.ToString(3) ?? "未知"}", IsTextSelectionEnabled = true, Opacity = .7 });
        body.Children.Add(new TextBlock { Text = "为 Windows 11 打造的应用启动台。支持拼音搜索、文件夹整理、置顶与常用应用智能排序。", TextWrapping = TextWrapping.Wrap });
        body.Children.Add(new TextBlock { Text = "数据与隐私", FontSize = 18, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        body.Children.Add(new TextBlock { Text = "设置、布局与使用记录保存在本机。使用记录仅用于应用排序，隐藏仅影响浏览入口，应用仍可搜索和启动。", TextWrapping = TextWrapping.Wrap, Opacity = .7 });
        body.Children.Add(new TextBlock { Text = Core.StateStore.DataDirectory, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true, Opacity = .7 });
        body.Children.Add(Button("打开数据文件夹", () =>
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Core.StateStore.DataDirectory) { UseShellExecute = true }); }
            catch (Exception ex) { notice.Text = "无法打开数据文件夹：" + ex.Message; }
        }));
    }
}
