namespace NcerLauncher.Core;

public enum ActivationRequest : byte { Open = (byte)'O', OpenPrimary = (byte)'P', ToggleTaskbar = (byte)'T', Settings = (byte)'S', DisableTaskbar = (byte)'D' }

public static class ActivationRequests
{
    public static ActivationRequest FromArguments(IEnumerable<string> arguments)
    {
        var args = arguments.ToHashSet(StringComparer.Ordinal);
        if (args.Contains("--settings")) return ActivationRequest.Settings;
        return args.Contains("--monitor=primary") ? ActivationRequest.OpenPrimary : ActivationRequest.Open;
    }
    public static bool IsValid(byte value) => value is (byte)'O' or (byte)'P' or (byte)'S' or (byte)'D' or (byte)'T';
}
