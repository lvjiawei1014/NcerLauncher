using Microsoft.UI.Xaml;
using NcerLauncher.Services;
#if MSIX
using Microsoft.Windows.AppLifecycle;
#endif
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
        var arguments = Environment.GetCommandLineArgs();
        bool background = arguments.Contains("--background");
#if MSIX
        background |= AppInstance.GetCurrent().GetActivatedEventArgs()?.Kind == ExtendedActivationKind.StartupTask;
#endif
        mutex = new Mutex(false, "Local\\NcerLauncher.SingleInstance" + (MainWindow.InteractionDataDirectory is { } testDirectory ? "." + Core.AppIdentity.Hash(testDirectory) : ""));
        var request = Core.ActivationRequests.FromArguments(arguments);
        bool ownsMutex;
        try { ownsMutex = mutex.WaitOne(0); }
        catch (AbandonedMutexException) { ownsMutex = true; }
        if (!ownsMutex)
        {
            if (!background && !await ActivationServer.SendAsync(request))
            {
                Localization.AppStrings.Initialize(Core.StateStore.ReadLanguagePreference(MainWindow.InteractionDataDirectory));
                Native.MessageBox(0, T("SwitchEdition"), "NcerLauncher", 0x40);
            }
            Exit();
            return;
        }
        Localization.AppStrings.Initialize(Core.StateStore.ReadLanguagePreference(MainWindow.InteractionDataDirectory));
        window = new MainWindow();
        if (background) window.InitializeInBackground();
        else window.HandleActivation(request);
    }
}
