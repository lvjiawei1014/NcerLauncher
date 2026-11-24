using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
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
        owner = main;
        navigation.Language = Localization.AppStrings.Language;
        Title = T("SettingsTitle");
        ApplySettingsTheme();
        var work = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
        double scale = Native.GetDpiForWindow(WindowNative.GetWindowHandle(this)) / 96.0;
        int width = Math.Min((int)(900 * scale), work.Width - 48), height = Math.Min((int)(680 * scale), work.Height - 48);
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(work.X + (work.Width - width) / 2, work.Y + (work.Height - height) / 2, width, height));
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"));
        foreach (var (id, glyph) in new[] { ("General", Symbol.Setting), ("Appearance", Symbol.Pictures), ("ManageApps", Symbol.AllApps), ("Guide", Symbol.Help) })
        {
            var item = new NavigationViewItem { Tag = id, Content = T(id), Icon = new SymbolIcon(glyph) };
            AutomationProperties.SetAutomationId(item, "Settings." + id);
            navigation.MenuItems.Add(item);
        }
        var about = new NavigationViewItem { Tag = "About", Content = T("About"), Icon = new SymbolIcon(Symbol.Help) };
        AutomationProperties.SetAutomationId(about, "Settings.About");
        navigation.FooterMenuItems.Add(about);
        navigation.Content = new ScrollViewer { Content = body, HorizontalContentAlignment = HorizontalAlignment.Stretch, HorizontalScrollMode = ScrollMode.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        navigation.SelectionChanged += (_, _) => Render();
        Content = navigation;
        SystemBackdrop = new MicaBackdrop();
        navigation.SelectedItem = navigation.MenuItems[0];
        owner.VM.Changed += OnChanged;
#if !MSIX
        owner.TaskbarEntryChanged += UpdateTaskbarEntry;
#endif
        owner.BackgroundModeChanged += SyncBackgroundMode;
        Closed += (_, _) =>
        {
            owner.VM.Changed -= OnChanged;
#if !MSIX
            owner.TaskbarEntryChanged -= UpdateTaskbarEntry;
#endif
            owner.BackgroundModeChanged -= SyncBackgroundMode;
        };
    }
    internal void SelectPage(string name)
    {
        navigation.SelectedItem = navigation.MenuItems.Concat(navigation.FooterMenuItems).OfType<NavigationViewItem>()
            .FirstOrDefault(item => item.Tag as string == name) ?? navigation.MenuItems[0];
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
            Heading(T("General"), T("GeneralIntro"));
            AddLanguageSettings();
            AddStartupSettings();
#if !MSIX
            AddTaskbarEntrySettings();
#endif
            body.Children.Add(new TextBlock { Text = T("LauncherHotkey"), FontSize = 17 });
            var modifiers = new ComboBox { Header = T("KeyModifiers"), ItemsSource = new[] { "Ctrl + Alt", "Ctrl + Shift", "Alt + Shift", "Alt" }, SelectedIndex = owner.VM.State.HotkeyModifiers == 1 ? 3 : owner.VM.State.HotkeyModifiers == 6 ? 1 : owner.VM.State.HotkeyModifiers == 5 ? 2 : 0, Width = 220 };
            var keys = new[] { "Space" }.Concat(Enumerable.Range(1, 11).Select(i => "F" + i)).Concat(Enumerable.Range('A', 26).Select(i => ((char)i).ToString())).ToList();
            string current = owner.VM.State.HotkeyKey == 32 ? "Space" : owner.VM.State.HotkeyKey >= 112 ? "F" + (owner.VM.State.HotkeyKey - 111) : ((char)owner.VM.State.HotkeyKey).ToString();
            var keyChoice = new ComboBox { Header = T("Key"), ItemsSource = keys, SelectedItem = current, Width = 220 };
            body.Children.Add(modifiers); body.Children.Add(keyChoice);
            body.Children.Add(Button(T("SaveHotkey"), () =>
            {
                var oldModifiers = owner.VM.State.HotkeyModifiers; var oldKey = owner.VM.State.HotkeyKey;
                string value = (string)(keyChoice.SelectedItem ?? "Space");
                owner.VM.State.HotkeyModifiers = modifiers.SelectedIndex == 3 ? 1u : modifiers.SelectedIndex == 1 ? 6u : modifiers.SelectedIndex == 2 ? 5u : 3u;
                owner.VM.State.HotkeyKey = value == "Space" ? 32u : value.Length > 1 && value.StartsWith('F') ? 111u + uint.Parse(value[1..]) : value[0];
                if (owner.ApplyHotkey()) { owner.VM.Save(); notice.Text = T("HotkeySaved"); }
                else { owner.VM.State.HotkeyModifiers = oldModifiers; owner.VM.State.HotkeyKey = oldKey; owner.ApplyHotkey(); notice.Text = T("HotkeyRestored"); }
            }));
            body.Children.Add(new TextBlock { Text = T("TrayHelp"), TextWrapping = TextWrapping.Wrap, Opacity = .65 });
        }
        else if (navigation.SelectedItem == navigation.MenuItems[1])
        {
            Heading(T("Appearance"), T("AppearanceIntro"));
            var theme = new ComboBox { Header = T("Theme"), ItemsSource = new[] { T("SystemTheme"), T("Light"), T("Dark") }, SelectedIndex = owner.VM.State.Theme == "Light" ? 1 : owner.VM.State.Theme == "Dark" ? 2 : 0, Width = 220 };
            theme.SelectionChanged += (_, _) =>
            {
                owner.VM.State.Theme = theme.SelectedIndex == 1 ? "Light" : theme.SelectedIndex == 2 ? "Dark" : "Default";
                owner.VM.Save();
                owner.ApplyAppearance();
                ApplySettingsTheme();
            };
            body.Children.Add(theme);
            var displayMode = new ComboBox { Header = T("DisplayMode"), ItemsSource = new[] { T("Fullscreen"), T("Windowed") }, SelectedIndex = owner.VM.State.WindowedMode ? 1 : 0, Width = 220 };
            displayMode.SelectionChanged += (_, _) => owner.SetWindowedMode(displayMode.SelectedIndex == 1);
            body.Children.Add(displayMode);
            var modeChoice = new ComboBox { Header = T("Background"), ItemsSource = MainWindow.BackgroundOptions.Select(option => option.Label).ToArray(), Width = 220 };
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
                Header = TF("TintOpacityValue", tintOpacity), Minimum = 0, Maximum = 100, StepFrequency = 1,
                Value = tintOpacity, Width = 320, HorizontalAlignment = HorizontalAlignment.Left,
                IsEnabled = owner.VM.State.HideWallpaper
            };
            AutomationProperties.SetName(tint, T("TintOpacity"));
            tintOpacityChoice = tint;
            tint.ValueChanged += (_, args) =>
            {
                int percent = (int)Math.Round(args.NewValue);
                tint.Header = TF("TintOpacityValue", percent);
                owner.SetTranslucentTintOpacity(percent);
            };
            body.Children.Add(tint);
            var iconBackground = new ToggleSwitch { OnContent = T("On"), OffContent = T("Off"), Header = T("IconBackground"), IsOn = owner.VM.State.ShowIconBackground };
            iconBackground.Toggled += (_, _) => { owner.VM.State.ShowIconBackground = iconBackground.IsOn; owner.VM.Save(); };
            body.Children.Add(iconBackground);
            var size = new Slider { Header = T("IconSize"), Minimum = 56, Maximum = 96, StepFrequency = 8, Value = owner.VM.State.IconSize, Width = 320, HorizontalAlignment = HorizontalAlignment.Left };
            size.ValueChanged += (_, _) => { owner.VM.State.IconSize = (int)size.Value; owner.VM.Save(); }; body.Children.Add(size);
            var nameSize = new Slider { Header = T("AppFolderNameSize"), Minimum = 10, Maximum = 24, StepFrequency = 1, Value = owner.VM.State.NameFontSize, Width = 320, HorizontalAlignment = HorizontalAlignment.Left };
            nameSize.ValueChanged += (_, _) => { owner.VM.State.NameFontSize = (int)nameSize.Value; owner.VM.Save(); }; body.Children.Add(nameSize);
            body.Children.Add(new TextBlock { Text = T("BackgroundHelp"), TextWrapping = TextWrapping.Wrap, Opacity = .65 });
        }
        else if (navigation.SelectedItem == navigation.MenuItems[2])
        {
            Heading(T("ManageApps"), TF("ManageAppsIntro", owner.VM.Apps.Count));
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            actions.Children.Add(Button(T("AddApp"), async () => await owner.AddApplicationAsync(WindowNative.GetWindowHandle(this))));
            actions.Children.Add(Button(T("RefreshList"), async () => { await owner.VM.RefreshAsync(); notice.Text = owner.VM.Status; })); body.Children.Add(actions);
            body.Children.Add(new TextBlock { Text = T("AppSorting"), FontSize = 18 });
            var sort = new ComboBox { Header = T("DefaultSort"), ItemsSource = new[] { T("SmartSort"), T("ManualSort") }, SelectedIndex = owner.VM.State.SmartSortDefault ? 0 : 1, Width = 220 };
            sort.SelectionChanged += (_, _) => { owner.VM.State.SmartSortDefault = sort.SelectedIndex == 0; owner.VM.Save(); };
            body.Children.Add(sort);
            body.Children.Add(new TextBlock { Text = T("SortHelp"), TextWrapping = TextWrapping.Wrap, Opacity = .65 });
            var expire = new ToggleSwitch { OnContent = T("On"), OffContent = T("Off"), Header = T("ExpirePins"), IsOn = owner.VM.State.ExpireUnusedPins };
            expire.Toggled += (_, _) => { owner.VM.State.ExpireUnusedPins = expire.IsOn; owner.VM.Save(); };
            body.Children.Add(expire);
            int[] days = [14, 30, 60, 90];
            var expiryDays = new ComboBox { Header = T("InactivityPeriod"), ItemsSource = days.Select(d => TF("Days", d)).ToArray(), SelectedIndex = Array.IndexOf(days, owner.VM.State.PinExpiryDays), IsEnabled = owner.VM.State.ExpireUnusedPins, Width = 220 };
            expiryDays.SelectionChanged += (_, _) => { if (expiryDays.SelectedIndex >= 0) { owner.VM.State.PinExpiryDays = days[expiryDays.SelectedIndex]; owner.VM.Save(); } };
            body.Children.Add(expiryDays);
            body.Children.Add(new TextBlock { Text = T("UsageHelp"), TextWrapping = TextWrapping.Wrap, Opacity = .65 });
            if (owner.VM.Usage.LastError is { } usageError) body.Children.Add(new TextBlock { Text = T(usageError), TextWrapping = TextWrapping.Wrap, Opacity = .65 });
            body.Children.Add(new TextBlock { Text = T("Hidden"), FontSize = 18 });
            foreach (var id in owner.VM.State.Hidden.Where(id => owner.VM.Find(id) is not null || owner.VM.Folder(id) is not null).ToArray())
            {
                var row = new Grid(); row.ColumnDefinitions.Add(new()); row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
                row.Children.Add(new TextBlock { Text = TF(owner.VM.Folder(id) is null ? "AppNameLabel" : "FolderNameLabel", owner.VM.Name(id)), VerticalAlignment = VerticalAlignment.Center });
                var restore = Button(T("Unhide"), () => { owner.VM.SetHidden(id, false); }); Grid.SetColumn(restore, 1); row.Children.Add(restore); body.Children.Add(row);
            }
            if (owner.VM.State.Hidden.Count == 0) body.Children.Add(new TextBlock { Text = T("NoHidden"), Opacity = .6 });
        }
        else if (navigation.SelectedItem == navigation.MenuItems[3]) RenderGuide();
        else RenderAbout();
        body.Children.Add(notice);
    }

    private void RenderAbout()
    {
        Heading(T("About"), T("AboutIntro"));
        body.Children.Add(new Image
        {
            Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.png"))),
            Width = 96, Height = 96, HorizontalAlignment = HorizontalAlignment.Left
        });
        body.Children.Add(new TextBlock { Text = "NcerLauncher", FontSize = 24, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        var version = typeof(App).Assembly.GetName().Version;
        body.Children.Add(new TextBlock { Text = TF("Version", version?.ToString(3) ?? T("Unknown")), IsTextSelectionEnabled = true, Opacity = .7 });
#if MSIX
        const string distribution = "Microsoft Store · MSIX";
#else
        string distribution = T("DesktopEdition");
#endif
        body.Children.Add(new TextBlock { Text = distribution, Opacity = .7 });
        body.Children.Add(new TextBlock { Text = T("AppDescription"), TextWrapping = TextWrapping.Wrap });
        body.Children.Add(new TextBlock { Text = T("DataPrivacy"), FontSize = 18, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        body.Children.Add(new TextBlock { Text = T("PrivacySummary"), TextWrapping = TextWrapping.Wrap, Opacity = .7 });
        body.Children.Add(new TextBlock { Text = Core.StateStore.DataDirectory, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true, Opacity = .7 });
        body.Children.Add(Button(T("OpenDataFolder"), () =>
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Core.StateStore.DataDirectory) { UseShellExecute = true }); }
            catch (Exception ex) { notice.Text = TextError("DataFolderFailed", ex); }
        }));
    }
}
