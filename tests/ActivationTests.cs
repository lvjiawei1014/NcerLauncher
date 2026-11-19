using NcerLauncher.Core;
using System.Text.Json;

static class ActivationTests
{
    public static void Run(Action<bool, string> check)
    {
        check(ActivationRequests.FromArguments([]) == ActivationRequest.Open, "Ordinary activation retains cursor monitor behavior");
        check(ActivationRequests.FromArguments(["--open", "--monitor=primary"]) == ActivationRequest.OpenPrimary, "Taskbar activation targets primary monitor");
        check(ActivationRequests.FromArguments(["--settings", "--monitor=primary"]) == ActivationRequest.Settings, "Settings activation does not open launcher");
        check(ActivationRequests.IsValid((byte)'T'), "Taskbar toggle has a separate pipe command");
        check(!ActivationRequests.IsValid(0) && !ActivationRequests.IsValid(255) && ActivationRequests.IsValid((byte)'P'), "Unknown pipe requests are rejected");
        check(!JsonSerializer.Deserialize<LauncherState>("{}")!.TaskbarEntryEnabled, "Existing configuration does not enable Explorer extension");
        check(JsonSerializer.Deserialize<LauncherState>(JsonSerializer.Serialize(new LauncherState { TaskbarEntryEnabled = true }))!.TaskbarEntryEnabled, "Taskbar preference round trips");
    }
}
