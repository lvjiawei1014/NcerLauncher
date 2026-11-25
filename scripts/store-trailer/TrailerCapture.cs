// This driver is compiled only into the media build. FFmpeg records the monitor independently.
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using NcerLauncher.Services;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Windows.Foundation;

namespace NcerLauncher;

public sealed partial class MainWindow
{
    [DllImport("user32.dll")] private static extern bool PostMessageW(nint hwnd, uint msg, nint w, nint l);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint hwnd, uint flag);
    private delegate bool EnumWindowCallback(nint hwnd, nint data);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowCallback callback, nint data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowExW(nint parent, nint after, string cls, string? name);

    private static nint VisibleDesktopIcons()
    {
        nint icons = 0;
        EnumWindows((window, _) =>
        {
            var view = FindWindowExW(window, 0, "SHELLDLL_DefView", null);
            if (view == 0) return true;
            var list = FindWindowExW(view, 0, "SysListView32", null);
            if (!Native.IsWindowVisible(list)) return true;
            icons = list;
            return false;
        }, 0);
        return icons;
    }

    partial void StartStoreTrailerCapture()
    {
        var arg = Environment.GetCommandLineArgs().FirstOrDefault(a => a.StartsWith("--trailer-shot="));
        if (arg != null && InteractionDataDirectory != null) _ = RecordDesktopActionsAsync(arg.Split('=')[1]);
    }

    private static int[] WindowBounds(nint handle)
    {
        if (!Native.GetWindowRect(handle, out var r)) throw new IOException("Cannot locate recording window.");
        return [r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top];
    }

    private static async Task WaitForFile(string path, int seconds)
    {
        var elapsed = Stopwatch.StartNew();
        while (!File.Exists(path))
        {
            if (Path.GetFileName(path) == "go" && File.Exists(Path.Combine(Path.GetDirectoryName(path)!, "stop")))
                throw new OperationCanceledException("Recorder stopped during pre-roll.");
            if (elapsed.Elapsed.TotalSeconds > seconds) throw new TimeoutException(Path.GetFileName(path));
            await Task.Delay(20);
        }
    }

    private async Task RecordDesktopActionsAsync(string shot)
    {
        var dir = InteractionDataDirectory!;
        var events = new Dictionary<string, double>();
        var rects = new Dictionary<string, int[]>();
        var clock = new Stopwatch();
        void Mark(string name) => events[name] = clock.Elapsed.TotalSeconds;
        async Task At(double seconds)
        {
            var delay = TimeSpan.FromSeconds(seconds) - clock.Elapsed;
            if (delay > TimeSpan.Zero) await Task.Delay(delay);
        }
        Button Tile(string id) => AppGrid.Children.OfType<Button>().Single(b => (string)b.Tag == id);
        Point Center(FrameworkElement e)
        {
            var r = ElementBounds(e);
            return new(r.X + r.Width / 2, r.Y + r.Height / 2);
        }
        void Cursor(Point p)
        {
            var r = WindowBounds(hwnd);
            var scale = Root.XamlRoot.RasterizationScale;
            SetCursorPos(r[0] + (int)(scale * p.X), r[1] + (int)(scale * p.Y));
        }

        Window? slate = null;
        dynamic? desktopShell = null;
        nint icons = 0;
        Process? calculator = null;
        nint calculatorWindow = 0;
        Native.GetCursorPos(out var originalPointer);
        try
        {
            await Task.Delay(1000);
            if (!ui.AnimationsEnabled || !FolderAnimationsEnabled || !ui.AdvancedEffectsEnabled)
                throw new InvalidOperationException("Enable Windows animations and transparency for this recording.");
            if (VM.State.Theme != "Light" || VM.State.IconSize != 72)
                throw new InvalidOperationException("Expected Light theme and 72 DIP icons.");
            if (shot == "search" && Process.GetProcessesByName("CalculatorApp")
                .Any(p => p.MainWindowHandle != 0 && Native.IsWindowVisible(GetAncestor(p.MainWindowHandle, 2))))
                throw new InvalidOperationException("Calculator is already open in this session.");

            desktopShell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!);
            desktopShell!.MinimizeAll();
            icons = VisibleDesktopIcons();
            if (icons != 0) Native.ShowWindow(icons, 0);
            // A small pre-roll slate synchronizes the capture without covering the desktop.
            slate = new Window { Content = new Grid { Background = new SolidColorBrush(Microsoft.UI.Colors.Magenta) } };
            var presenter = OverlappedPresenter.Create();
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsResizable = false;
            presenter.IsAlwaysOnTop = true;
            slate.AppWindow.SetPresenter(presenter);
            var monitor = DisplayArea.Primary.OuterBounds;
            slate.AppWindow.MoveAndResize(new(monitor.X, monitor.Y, 64, 64));
            slate.AppWindow.IsShownInSwitchers = false;
            slate.Activate();
            await Task.Delay(400);
            rects["screen"] = [monitor.X, monitor.Y, monitor.Width, monitor.Height];
            var screen = rects["screen"];
            SetCursorPos(screen[0] + screen[2] / 2, screen[1] + screen[3] / 2);
            ShowLauncher(); await Task.Delay(750);
            VM.Report(TF("AppCount", VM.Apps.Count));
            if (Root.ActualTheme != ElementTheme.Light || tiles.Count < 8) throw new InvalidOperationException("Launcher not ready.");
            rects["window"] = WindowBounds(hwnd);
            Cursor(new(Root.ActualWidth * .84, Root.ActualHeight * .68));
            if (shot == "open")
            {
                HideLauncher(); await Task.Delay(500);
                if (!ApplyHotkey()) throw new InvalidOperationException("Alt+Space is already in use.");
            }
            File.WriteAllText(Path.Combine(dir, "ready"), "");
            await WaitForFile(Path.Combine(dir, "go"), 30);
            slate.AppWindow.Hide();
            clock.Start();
            if (shot == "open")
            {
                await At(.42); Mark("open");
                PostMessageW(hwnd, 0x312, 1, (32 << 16) | 1);
                await At(1.2);
                if (!Native.IsWindowVisible(hwnd)) throw new InvalidOperationException("Hotkey did not open launcher.");
            }
            else if (shot == "search")
            {
                var query = VM.State.UiLanguage == "zh-CN" ? "jsq" : "calc";
                for (int i = 0; i < query.Length; i++)
                {
                    await At(.64 + .32 * i); Mark("key" + i);
                    SearchBox.Text += query[i]; SearchBox.SelectionStart = SearchBox.Text.Length;
                }
                await At(3.4);
                if ((string)tiles[selection].Tag != "calculator") throw new InvalidOperationException("Unexpected search result.");
                Mark("enter"); ActivateTile("calculator");
                for (int i = 0; i < 45; i++)
                {
                    await Task.Delay(80);
                    calculator ??= Process.GetProcessesByName("CalculatorApp").FirstOrDefault();
                    calculator?.Refresh();
                    if (calculator?.MainWindowHandle is not (null or 0)) break;
                }
                var handle = calculator?.MainWindowHandle ?? 0;
                if (handle == 0) throw new InvalidOperationException("Calculator did not open.");
                await Task.Delay(650); // Allow the system app to finish restoring its last window placement.
                // A packaged Calculator can expose a child CoreWindow. Follow its real
                // top-level frame, leaving the user's saved window placement intact.
                calculatorWindow = GetAncestor(handle, 2);
                rects["calculator"] = WindowBounds(calculatorWindow); Mark("calculator");
            }
            else if (shot == "folder")
            {
                var source = Tile("paint"); var target = Tile("photos");
                var from = Center(TileIcon(source)); var to = Center(TileIcon(target));
                Cursor(from); await At(.52); Mark("drag");
                pressedTile = source; pressPoint = pointerPoint = from; StartDrag();
                const double duration = 1.05;
                while (true)
                {
                    double p = Math.Clamp((clock.Elapsed.TotalSeconds - events["drag"]) / duration, 0, 1);
                    double smooth = p * p * (3 - 2 * p);
                    pointerPoint = new(from.X + (to.X - from.X) * smooth, from.Y + (to.Y - from.Y) * smooth);
                    Cursor(pointerPoint); PositionGhost(); UpdateDrag();
                    if (p >= 1) break;
                    await Task.Delay(12);
                }
                await At(2.45); UpdateDrag();
                if (!groupWasReady) throw new InvalidOperationException("No merge preview.");
                Mark("drop"); CompleteDragDrop(); await Task.Delay(500);
                var folder = VM.State.Folders.Single(f => f.Children.Contains("paint") && f.Children.Contains("photos"));
                Cursor(Center(TileIcon(Tile(folder.Id)))); await At(4.15);
                Mark("expand"); ActivateTile(folder.Id);
                await folderOpenCompletion.Task.WaitAsync(TimeSpan.FromSeconds(3));
                if (FolderGrid.Children.OfType<Button>().Count() != 2) throw new InvalidOperationException("Folder did not open.");
                await At(6.65); Mark("collapse"); CloseFolder();
                await folderCloseCompletion.Task.WaitAsync(TimeSpan.FromSeconds(3));
            }
            else if (shot == "display")
            {
                Cursor(Center(SettingsButton)); await At(.8); Mark("menu");
                quickSettings.ShowAt(SettingsButton); await Task.Delay(300);
                var sub = quickSettings.Items.OfType<MenuFlyoutSubItem>().First();
                var peer = FrameworkElementAutomationPeer.CreatePeerForElement(sub);
                Cursor(Center(sub)); await At(2.05); Mark("submenu");
                ((IExpandCollapseProvider)peer.GetPattern(PatternInterface.ExpandCollapse)).Expand();
                await Task.Delay(350);
                var option = sub.Items.OfType<RadioMenuFlyoutItem>().First();
                var corner = option.TransformToVisual(Root).TransformPoint(new Point());
                var scale = Root.XamlRoot.RasterizationScale;
                var win = rects["window"];
                rects["option"] = [win[0]+(int)(corner.X*scale), win[1]+(int)(corner.Y*scale),
                    (int)(option.ActualWidth*scale), (int)(option.ActualHeight*scale)];
                Cursor(Center(option)); await At(3.95); Mark("fullscreen");
                var opt = FrameworkElementAutomationPeer.CreatePeerForElement(option);
                if (opt.GetPattern(PatternInterface.Invoke) is IInvokeProvider invoke) invoke.Invoke();
                else if (opt.GetPattern(PatternInterface.Toggle) is IToggleProvider toggle) toggle.Toggle();
                else ((ISelectionItemProvider)opt.GetPattern(PatternInterface.SelectionItem)).Select();
                await Task.Delay(500);
                if (WindowedMode || AppWindow.Presenter.Kind != AppWindowPresenterKind.FullScreen)
                    throw new InvalidOperationException("Fullscreen transition failed.");
            }
            else throw new ArgumentException(shot);
            var seconds = double.Parse(Environment.GetCommandLineArgs().Single(a => a.StartsWith("--shot-seconds=")).Split('=')[1],
                System.Globalization.CultureInfo.InvariantCulture);
            await At(seconds + .6);
            File.WriteAllText(Path.Combine(dir, "take.json"), JsonSerializer.Serialize(new { shot, events, rects, seconds }));
            await WaitForFile(Path.Combine(dir, "stop"), 20);
        }
        catch (Exception ex) { File.WriteAllText(Path.Combine(dir, "error.txt"), ex.ToString()); }
        finally
        {
            if (calculatorWindow != 0) Native.PostMessage(calculatorWindow, 0x10, 0, 0);
            else calculator?.CloseMainWindow();
            calculator?.Dispose(); slate?.Close();
            if (icons != 0) Native.ShowWindow(icons, 5);
            if (desktopShell != null) { desktopShell.UndoMinimizeALL(); Marshal.FinalReleaseComObject(desktopShell); }
            SetCursorPos(originalPointer.X, originalPointer.Y);
            ExitApp();
        }
    }
}
