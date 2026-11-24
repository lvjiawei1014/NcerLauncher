using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NcerLauncher.Core;

namespace NcerLauncher;

public sealed partial class SettingsWindow
{
    private void RenderGuide()
    {
        Heading(T("Guide"), T("GuideIntro"));
        var enabled = new ToggleSwitch { OnContent = T("On"), OffContent = T("Off"), Header = T("ShowTips"), IsOn = owner.VM.State.Guidance.Enabled };
        enabled.Toggled += (_, _) => { owner.VM.State.Guidance.Enabled = enabled.IsOn; owner.VM.SaveGuidance(); };
        body.Children.Add(enabled);
        body.Children.Add(Button(T("ResetTips"), () =>
        {
            owner.VM.Guidance.Reset(); owner.VM.SaveGuidance(); notice.Text = T("TipsReset");
        }));
        foreach (var topic in GuidanceService.Topics)
        {
            body.Children.Add(new TextBlock { Text = T(topic.TitleKey), FontSize = 18, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
            body.Children.Add(new TextBlock { Text = T(topic.DescriptionKey), TextWrapping = TextWrapping.Wrap });
            if (topic.Page is { } page) body.Children.Add(Button(TF("GoToPage", T(page)), () => SelectPage(page)));
        }
        void Explain(string title, string text)
        {
            body.Children.Add(new TextBlock { Text = title, FontSize = 18, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
            body.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap });
        }
        Explain(T("ShowHideTitle"), T("ShowHideBody"));
        Explain(T("PinSortTitle"), T("PinSortBody"));
        Explain(T("AddApp"), T("AddAppsBody"));
        Explain(T("MoveOutTitle"), T("MoveOutBody"));
    }
}
