using Microsoft.UI.Xaml;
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
        var display = new MenuFlyoutSubItem { Text = "显示模式", Icon = new SymbolIcon(Symbol.FullScreen) };
        foreach (bool windowed in new[] { false, true })
        {
            var item = new RadioMenuFlyoutItem { Text = windowed ? "窗口" : "全屏", GroupName = "QuickDisplay", IsChecked = VM.State.WindowedMode == windowed };
            item.Click += (_, _) => { quickSettings.Hide(); SetWindowedMode(windowed); };
            display.Items.Add(item);
        }
        quickSettings.Items.Add(display);
        var sorting = new MenuFlyoutSubItem { Text = "排序方式", Icon = new SymbolIcon(Symbol.Sort) };
        foreach (bool smart in new[] { true, false })
        {
            var item = new RadioMenuFlyoutItem { Text = smart ? "智能排序" : "手动排序", GroupName = "QuickSorting", IsChecked = VM.Ordering.IsSmart(null) == smart };
            item.Click += (_, _) => VM.SetSmartSort(null, smart);
            sorting.Items.Add(item);
        }
        quickSettings.Items.Add(sorting);
        MenuFlyoutSubItem Sizes(string title, Symbol icon, string group, int[] sizes, int current, Action<int> change)
        {
            var menu = new MenuFlyoutSubItem { Text = title, Icon = new SymbolIcon(icon) };
            foreach (int value in sizes)
            {
                var item = new RadioMenuFlyoutItem { Text = value + " px", GroupName = group, IsChecked = value == current };
                item.Click += (_, _) => change(value);
                menu.Items.Add(item);
            }
            return menu;
        }
        quickSettings.Items.Add(Sizes("图标大小", Symbol.ViewAll, "QuickIconSize", [56, 64, 72, 80, 88, 96], VM.State.IconSize,
            size => { VM.State.IconSize = size; VM.Save(); }));
        quickSettings.Items.Add(Sizes("名称字体大小", Symbol.FontSize, "QuickNameSize", Enumerable.Range(10, 15).ToArray(), VM.State.NameFontSize,
            size => { VM.State.NameFontSize = size; VM.Save(); }));
        var background = new MenuFlyoutSubItem { Text = "背景显示", Icon = new SymbolIcon(Symbol.Pictures) };
        foreach (var (mode, label) in BackgroundOptions)
        {
            var item = new RadioMenuFlyoutItem { Text = label, GroupName = "QuickBackground", IsChecked = VM.State.BackgroundMode == mode };
            item.Click += (_, _) => SetBackgroundMode(mode);
            background.Items.Add(item);
        }
        quickSettings.Items.Add(background);
        quickSettings.Items.Add(new MenuFlyoutSeparator());
        var more = new MenuFlyoutItem { Text = "更多设置…", Icon = new SymbolIcon(Symbol.Setting) };
        more.Click += (_, _) => { quickSettings.Hide(); OpenSettings(); };
        quickSettings.Items.Add(more);
    }

}
