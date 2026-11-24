using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace NcerLauncher;

public sealed partial class MainWindow
{
    private readonly MenuFlyout quickSettings = new();

    private void InitializeQuickSettings()
    {
        StyleMenu(quickSettings);
        quickSettings.Placement = FlyoutPlacementMode.TopEdgeAlignedRight;
        quickSettings.Opening += (_, _) => { NoteGuidanceActivity(); if (VM.Guidance.MarkUsed("quick")) VM.SaveGuidance(); PopulateQuickSettings(); };
        SettingsButton.Flyout = quickSettings;
    }

    private void PopulateQuickSettings()
    {
        quickSettings.Items.Clear();
        var display = new MenuFlyoutSubItem { Text = T("DisplayMode"), Icon = new SymbolIcon(Symbol.FullScreen) };
        AutomationProperties.SetAutomationId(display, "Quick.DisplayMode");
        foreach (bool windowed in new[] { false, true })
        {
            var item = new RadioMenuFlyoutItem { Text = windowed ? T("Windowed") : T("Fullscreen"), GroupName = "QuickDisplay", IsChecked = VM.State.WindowedMode == windowed };
            item.Click += (_, _) => { quickSettings.Hide(); SetWindowedMode(windowed); };
            display.Items.Add(item);
        }
        quickSettings.Items.Add(display);
        var sorting = new MenuFlyoutSubItem { Text = T("SortMode"), Icon = new SymbolIcon(Symbol.Sort) };
        AutomationProperties.SetAutomationId(sorting, "Quick.SortMode");
        foreach (bool smart in new[] { true, false })
        {
            var item = new RadioMenuFlyoutItem { Text = smart ? T("SmartSort") : T("ManualSort"), GroupName = "QuickSorting", IsChecked = VM.Ordering.IsSmart(null) == smart };
            item.Click += (_, _) => VM.SetSmartSort(null, smart);
            sorting.Items.Add(item);
        }
        quickSettings.Items.Add(sorting);
        MenuFlyoutSubItem Sizes(string key, Symbol icon, string group, int[] sizes, int current, Action<int> change)
        {
            var menu = new MenuFlyoutSubItem { Text = T(key), Icon = new SymbolIcon(icon) };
            AutomationProperties.SetAutomationId(menu, "Quick." + key);
            foreach (int value in sizes)
            {
                var item = new RadioMenuFlyoutItem { Text = TF("NameSizeValue", value), GroupName = group, IsChecked = value == current };
                AutomationProperties.SetAutomationId(item, group + "." + value.ToString(System.Globalization.CultureInfo.InvariantCulture));
                item.Click += (_, _) => change(value);
                menu.Items.Add(item);
            }
            return menu;
        }
        quickSettings.Items.Add(Sizes("IconSize", Symbol.ViewAll, "QuickIconSize", [56, 64, 72, 80, 88, 96], VM.State.IconSize,
            size => { VM.State.IconSize = size; VM.Save(); }));
        quickSettings.Items.Add(Sizes("NameSize", Symbol.FontSize, "QuickNameSize", Enumerable.Range(10, 15).ToArray(), VM.State.NameFontSize,
            size => { VM.State.NameFontSize = size; VM.Save(); }));
        var background = new MenuFlyoutSubItem { Text = T("Background"), Icon = new SymbolIcon(Symbol.Pictures) };
        AutomationProperties.SetAutomationId(background, "Quick.Background");
        foreach (var (mode, label) in BackgroundOptions)
        {
            var item = new RadioMenuFlyoutItem { Text = label, GroupName = "QuickBackground", IsChecked = VM.State.BackgroundMode == mode };
            AutomationProperties.SetAutomationId(item, "QuickBackground." + mode);
            item.Click += (_, _) => SetBackgroundMode(mode);
            background.Items.Add(item);
        }
        quickSettings.Items.Add(background);
        quickSettings.Items.Add(new MenuFlyoutSeparator());
        var more = new MenuFlyoutItem { Text = T("MoreSettings"), Icon = new SymbolIcon(Symbol.Setting) };
        more.Click += (_, _) => { quickSettings.Hide(); OpenSettings(); };
        quickSettings.Items.Add(more);
    }

}
