using System.Text.Json;

namespace NcerLauncher.Core;

public sealed class StateStore : IStateStore
{
    public static string DataDirectory =>
#if MSIX
        Windows.Storage.ApplicationData.Current.LocalFolder.Path;
#else
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NcerLauncher");
#endif
    private readonly string path;
    private readonly object gate = new();
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    public string? RecoveryMessage { get; private set; }
    public StateStore(string? directory = null)
    {
        Directory.CreateDirectory(directory ?? DataDirectory);
        path = Path.Combine(directory ?? DataDirectory, "settings.json");
    }

    private static LauncherState ReadState(string candidate, out JsonDocument document)
    {
        document = JsonDocument.Parse(File.ReadAllText(candidate));
        try
        {
            var state = document.RootElement.Deserialize<LauncherState>() ?? throw new JsonException();
            if (state.Version is not (1 or 2 or 3) || state.Order is null || state.Folders is null ||
                state.Hidden is null || state.Aliases is null || state.ManualApps is null ||
                state.PlacementOverrides is null || state.Folders.Any(f => f is null || f.Children is null))
                throw new JsonException("Unsupported settings format.");
            state.UiLanguage = UiLanguage.Normalize(state.UiLanguage);
            return state;
        }
        catch
        {
            document.Dispose();
            throw;
        }
    }

    public static string ReadLanguagePreference(string? directory = null)
    {
        string settings = Path.Combine(directory ?? DataDirectory, "settings.json");
        foreach (var candidate in new[] { settings, settings + ".bak" })
        {
            if (!File.Exists(candidate)) continue;
            try
            {
                var state = ReadState(candidate, out var document);
                document.Dispose();
                return state.UiLanguage;
            }
            catch (Exception ex) when (ex is JsonException or IOException or NotSupportedException or UnauthorizedAccessException) { }
        }
        return UiLanguage.System;
    }

    public LauncherState Load()
    {
        foreach (var candidate in new[] { path, path + ".bak" })
        {
            if (!File.Exists(candidate)) continue;
            try
            {
                var state = ReadState(candidate, out var parsed);
                using var document = parsed;
                var config = document.RootElement;
                if (!config.TryGetProperty(nameof(LauncherState.HideWallpaper), out _)
                    && config.TryGetProperty(nameof(LauncherState.BlurWallpaper), out _))
                    state.HideWallpaper = false;
                if (state.Version < 3 && !File.Exists(path + ".pre-flat-backup")) File.Copy(candidate, path + ".pre-flat-backup");
                if (state.Version == 1 && !File.Exists(path + ".v1-backup")) File.Copy(candidate, path + ".v1-backup");
                state.IconSize = Math.Clamp(state.IconSize, 56, 96);
                state.NameFontSize = Math.Clamp(state.NameFontSize, 10, 24);
                state.TranslucentTintOpacity = Math.Clamp(state.TranslucentTintOpacity, 0, 100);
                state.DirectorySmartSort ??= [];
                state.Guidance ??= new();
                state.Guidance.Shown ??= [];
                state.Guidance.Used ??= [];
                state.Pins ??= [];
                foreach (var pin in state.Pins.Where(p => p.Value is null || p.Value.PinnedUtc == default).Select(p => p.Key).ToArray()) state.Pins.Remove(pin);
                if (state.PinExpiryDays is not (14 or 30 or 60 or 90)) state.PinExpiryDays = 30;
                // Keep the v2 layout readable by older releases, and retain an exact pre-feature backup.
                if (!File.Exists(path + ".pre-0.3-backup")) File.Copy(candidate, path + ".pre-0.3-backup");
                return state;
            }
            catch (Exception ex) when (ex is JsonException or IOException or NotSupportedException)
            {
                RecoveryMessage = "SettingsRecovered";
                // Preserve the broken file for recovery; never overwrite the last good backup with it.
                if (candidate == path) File.Copy(path, path + ".damaged", true);
            }
        }
        return new();
    }
    public void Save(LauncherState state)
    {
        lock (gate)
        {
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(state, JsonOptions));
            if (File.Exists(path))
            {
                try { JsonSerializer.Deserialize<LauncherState>(File.ReadAllText(path)); File.Copy(path, path + ".bak", true); }
                catch (JsonException) { }
            }
            File.Move(path + ".tmp", path, true);
        }
    }
}


