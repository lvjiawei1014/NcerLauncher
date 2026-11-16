using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NcerLauncher.Core;

namespace NcerLauncher;

public sealed partial class SettingsWindow
{
    private void RenderGuide()
    {
        Heading("使用指南", "按需要了解功能，随时回来查看。");
        var enabled = new ToggleSwitch { Header = "显示使用提示", IsOn = owner.VM.State.Guidance.Enabled };
        enabled.Toggled += (_, _) => { owner.VM.State.Guidance.Enabled = enabled.IsOn; owner.VM.SaveGuidance(); };
        body.Children.Add(enabled);
        body.Children.Add(Button("重新显示提示", () =>
        {
            owner.VM.Guidance.Reset(); owner.VM.SaveGuidance(); notice.Text = "已重置，后续呼出时会按场景重新显示。提示开关保持当前设置。";
        }));
        foreach (var topic in GuidanceService.Topics)
        {
            body.Children.Add(new TextBlock { Text = topic.Title, FontSize = 18, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
            body.Children.Add(new TextBlock { Text = topic.Description, TextWrapping = TextWrapping.Wrap });
            if (topic.Page is { } page) body.Children.Add(Button("前往" + page, () => SelectPage(page)));
        }
        void Explain(string title, string text)
        {
            body.Children.Add(new TextBlock { Text = title, FontSize = 18, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
            body.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap });
        }
        Explain("呼出与收起", "默认按 Alt+Space 呼出，已有用户沿用保存的快捷键。可在常规设置中修改。点击空白或按 Esc 收起；Esc 会先取消拖拽、清空搜索或关闭文件夹。");
        Explain("置顶与智能排序", "右键应用或文件夹可置顶。智能排序按启动器内的使用情况排列；拖拽改动顺序后，目标目录切换为手动排序。置顶项与普通项分别整理。");
        Explain("添加应用", "在应用管理中选择“添加应用”，可添加 exe 或快捷方式；刷新列表重新发现开始菜单及商店应用。");
        Explain("移出文件夹", "拖出面板并停留片刻，文件夹收起后继续选择主界面位置，松手确认。也可右键选择“移回主界面”。文件夹只保留一层。");
    }
}
