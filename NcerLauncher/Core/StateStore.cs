using System.Text.Json;

namespace NcerLauncher.Core;

public sealed class StateStore : IStateStore
{
    public static string DataDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NcerLauncher");
    private readonly string path;
    private readonly object gate = new();
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    public string? RecoveryMessage { get; private set; }
    public StateStore(string? directory = null)
    {
        Directory.CreateDirectory(directory ?? DataDirectory);
        path = Path.Combine(directory ?? DataDirectory, "settings.json");
    }
    public LauncherState Load()
    {
        foreach (var candidate in new[] { path, path + ".bak" })
        {
            if (!File.Exists(candidate)) continue;
            try
            {
                var state = JsonSerializer.Deserialize<LauncherState>(File.ReadAllText(candidate)) ?? throw new JsonException();
                if (state.Version is not (1 or 2) || state.Order is null || state.Folders is null || state.Hidden is null || state.Aliases is null || state.ManualApps is null || state.PlacementOverrides is null || state.Folders.Any(f => f.Children is null)) throw new JsonException("不支持的配置格式");
                if (state.Version == 1 && !File.Exists(path + ".v1-backup")) File.Copy(candidate, path + ".v1-backup");
                state.IconSize = Math.Clamp(state.IconSize, 56, 96);
                return state;
            }
            catch (Exception ex) when (ex is JsonException or IOException or NotSupportedException)
            {
                RecoveryMessage = "配置读取失败，已尝试恢复备份。";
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


