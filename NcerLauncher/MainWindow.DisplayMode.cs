using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace NcerLauncher;

public sealed partial class MainWindow
{
    private bool WindowedMode => VM.State.WindowedMode;
    private double MinimumTileHeight => Math.Max(WindowedMode ? 112 : 140, VM.State.IconSize + NameHeight + (WindowedMode ? 12 : 22) + (Searching ? 16 : 0));
    private double LayoutChromeHeight => WindowedMode ? 144 : 210;

    public void SetWindowedMode(bool windowed)
    {
        if (WindowedMode == windowed) return;
        EndDrag(false);
        ResetFolder();
        VM.State.WindowedMode = windowed;
        ApplyDisplayMode();
        PositionWindow();
        page = 0;
        selection = 0;
        visualRevision++;
        VM.Save();
        Render();
    }

    private void ApplyDisplayMode()
    {
        if (WindowedMode)
        {
            if (AppWindow.Presenter is not OverlappedPresenter)
                AppWindow.SetPresenter(OverlappedPresenter.Create());
            var presenter = (OverlappedPresenter)AppWindow.Presenter;
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
        }
        else if (AppWindow.Presenter.Kind != AppWindowPresenterKind.FullScreen)
            AppWindow.SetPresenter(AppWindowPresenterKind.FullScreen);

        Surface.Margin = WindowedMode ? new Thickness(20, 12, 20, 12) : new Thickness(32, 32, 32, 24);
        Surface.RowSpacing = WindowedMode ? 8 : 16;
        Surface.RowDefinitions[0].Height = new GridLength(WindowedMode ? 48 : 60);
        Footer.Margin = new Thickness(0, 0, 0, WindowedMode ? 12 : 24);
        Footer.Padding = new Thickness(WindowedMode ? 20 : 32, 0, WindowedMode ? 20 : 32, 0);
        FolderPanel.Padding = new Thickness(WindowedMode ? 16 : 28);
        FolderContent.RowSpacing = WindowedMode ? 8 : 16;
        ApplyWindowOutline();
        ApplyLauncherFrame();
    }

    private void ApplyLauncherFrame()
    {
        Services.Native.RemoveLauncherFrame(hwnd, WindowedMode);
    }

    private void ApplyWindowOutline()
    {
        WindowOutline.Visibility = WindowedMode ? Visibility.Visible : Visibility.Collapsed;
        WindowOutline.BorderBrush = accessibility.HighContrast
            ? (Brush)Application.Current.Resources["SystemControlForegroundBaseHighBrush"]
            : new SolidColorBrush(Root.ActualTheme == ElementTheme.Light
                ? Windows.UI.Color.FromArgb(64, 0, 0, 0)
                : Windows.UI.Color.FromArgb(64, 255, 255, 255));
    }
}
