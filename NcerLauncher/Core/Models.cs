using System.Text.Json.Serialization;

namespace NcerLauncher.Core;

public sealed record AppSource(string Kind, string ShortcutPath, string[] DirectorySegments);

public sealed record AppEntry(string Id, string Name, string Target, string Kind = "Shell", string? Location = null)
{
    internal const string SystemSourceKind = "SystemEntry";
    internal const string ShellFolderKind = "ShellFolder";

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RegisteredAppId { get; init; }
    public string? IconLocation { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool HasDefaultShortcutArguments { get; init; }
    public string IconKey => AppIdentity.Hash(Id + "\0" + IconLocation + "\0" + Location);
    public List<AppSource> Sources { get; init; } = [];
    public string[] SearchKeywords { get; init; } = [];
    [JsonIgnore] public AppSource? PreferredSource => Sources.Where(s => s.Kind is "UserStartMenu" or "CommonStartMenu")
        .OrderBy(s => s.Kind == "UserStartMenu" ? 0 : 1).ThenBy(s => s.ShortcutPath, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
}

public sealed class FolderEntry
{
    public string Id { get; set; } = "folder:" + Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public List<string> Children { get; set; } = [];
    public string? ParentId { get; set; }
    public string? SourcePath { get; set; }
    public bool KeepWhenEmpty { get; set; }
}

public enum BackgroundMode { BlurredWallpaper, SharpWallpaper, Translucent }

public sealed class LauncherState
{
    public GuidanceState Guidance { get; set; } = new();
    public bool SmartSortDefault { get; set; } = true;
    public bool ExpireUnusedPins { get; set; } = true;
    public int PinExpiryDays { get; set; } = 30;
    public Dictionary<string, bool> DirectorySmartSort { get; set; } = [];
    public Dictionary<string, PinEntry> Pins { get; set; } = [];
    public int Version { get; set; } = 1;
    public bool SourceLayoutInitialized { get; set; }
    public Dictionary<string, string?> PlacementOverrides { get; set; } = [];
    public List<string> Order { get; set; } = [];
    public List<FolderEntry> Folders { get; set; } = [];
    public HashSet<string> Hidden { get; set; } = [];
    public Dictionary<string, string> Aliases { get; set; } = [];
    public List<AppEntry> ManualApps { get; set; } = [];
    public string Theme { get; set; } = "Default";
    [System.Text.Json.Serialization.JsonConverter(typeof(UiLanguagePreferenceConverter))]
    public string UiLanguage { get; set; } = Core.UiLanguage.System;
    public bool WindowedMode { get; set; } = true;
    public int IconSize { get; set; } = 72;
    public int NameFontSize { get; set; } = 14;
    public bool ShowIconBackground { get; set; }
    public bool BlurWallpaper { get; set; } = true;
    public bool HideWallpaper { get; set; } = true;
    public int TranslucentTintOpacity { get; set; } = 75;
    [JsonIgnore]
    public BackgroundMode BackgroundMode
    {
        get => HideWallpaper ? BackgroundMode.Translucent : BlurWallpaper ? BackgroundMode.BlurredWallpaper : BackgroundMode.SharpWallpaper;
        set
        {
            HideWallpaper = value == BackgroundMode.Translucent;
            if (!HideWallpaper) BlurWallpaper = value == BackgroundMode.BlurredWallpaper;
        }
    }
    public uint HotkeyModifiers { get; set; } = 1;
    public uint HotkeyKey { get; set; } = 32;
    public bool StartWithWindows { get; set; }
    public bool TaskbarEntryEnabled { get; set; }
}
public sealed record PinEntry(DateTimeOffset PinnedUtc, long Order);

public interface IAppCatalog { Task<IReadOnlyList<AppEntry>> EnumerateAsync(); }
public interface IAppLauncher { void Launch(AppEntry app); }
public interface IStateStore { LauncherState Load(); void Save(LauncherState state); }

public static class AppIdentity
{
    public static string Hash(string text) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)))[..32];
    public static string File(string target, string arguments = "") => Hash(System.IO.Path.GetFullPath(Environment.ExpandEnvironmentVariables(target)).ToUpperInvariant() + "\0" + arguments);
}
