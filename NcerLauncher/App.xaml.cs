using Microsoft.UI.Xaml;
using NcerLauncher.Services;
namespace NcerLauncher;
public partial class App : Application
{
    private Mutex? mutex;
    private MainWindow? window;
    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) => {
            Directory.CreateDirectory(Core.StateStore.DataDirectory);
            File.AppendAllText(Path.Combine(Core.StateStore.DataDirectory, "crash.log"), DateTimeOffset.Now + " " + e.Exception + Environment.NewLine);
        };
    }
    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        mutex = new Mutex(true, "Local\\NcerLauncher.SingleInstance" + (MainWindow.InteractionDataDirectory is { } testDirectory ? "." + Core.AppIdentity.Hash(testDirectory) : ""), out bool created);
        var request = Core.ActivationRequests.FromArguments(Environment.GetCommandLineArgs());
        if (!created) {
            bool delivered = await ActivationServer.SendAsync(request);
            if (!delivered && request == Core.ActivationRequest.Open) Native.PostMessage((nint)0xffff, ShellIntegration.WakeMessage, 0, 0);
            Exit(); return;
        }
        window = new MainWindow();
        if (Environment.GetCommandLineArgs().Contains("--background")) window.InitializeInBackground();
        else window.HandleActivation(request);
    }
}
