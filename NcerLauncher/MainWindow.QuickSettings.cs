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
        var sorting = new MenuFlyoutSubItem { Text = "排序方式" };
        foreach (bool smart in new[] { true, false })
        {
            var item = new RadioMenuFlyoutItem { Text = smart ? "智能排序" : "手动排序", GroupName = "QuickSorting", IsChecked = VM.Ordering.IsSmart(null) == smart };
            item.Click += (_, _) => VM.SetSmartSort(null, smart);
            sorting.Items.Add(item);
        }
        quickSettings.Items.Add(sorting);
        MenuFlyoutSubItem Sizes(string title, string group, int[] sizes, int current, Action<int> change)
        {
            var menu = new MenuFlyoutSubItem { Text = title };
            foreach (int value in sizes)
            {
                var item = new RadioMenuFlyoutItem { Text = value + " px", GroupName = group, IsChecked = value == current };
                item.Click += (_, _) => change(value);
                menu.Items.Add(item);
            }
            return menu;
        }
        quickSettings.Items.Add(Sizes("图标大小", "QuickIconSize", [56, 64, 72, 80, 88, 96], VM.State.IconSize,
            size => { VM.State.IconSize = size; VM.Save(); }));
        quickSettings.Items.Add(Sizes("名称字体大小", "QuickNameSize", Enumerable.Range(10, 15).ToArray(), VM.State.NameFontSize,
            size => { VM.State.NameFontSize = size; VM.Save(); }));
        var background = new MenuFlyoutSubItem { Text = "背景显示" };
        foreach (bool blur in new[] { true, false })
        {
            var item = new RadioMenuFlyoutItem { Text = blur ? "模糊" : "原图", GroupName = "QuickBackground", IsChecked = VM.State.BlurWallpaper == blur };
            item.Click += (_, _) => SetBlurWallpaper(blur);
            background.Items.Add(item);
        }
        quickSettings.Items.Add(background);
        quickSettings.Items.Add(new MenuFlyoutSeparator());
        var more = new MenuFlyoutItem { Text = "更多设置…", Icon = new SymbolIcon(Symbol.Setting) };
        more.Click += (_, _) => { quickSettings.Hide(); OpenSettings(); };
        quickSettings.Items.Add(more);
    }

}
