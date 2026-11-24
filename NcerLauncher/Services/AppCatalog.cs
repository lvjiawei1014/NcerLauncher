using System.Diagnostics;
using System.Runtime.InteropServices;
using NcerLauncher.Core;

namespace NcerLauncher.Services;

public sealed class AppCatalog : IAppCatalog, IAppLauncher
{
    internal const string ExplorerAppId = "Microsoft.Windows.Explorer";
    internal static string ExplorerPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");

    internal static bool IsDiscovered(AppEntry app) =>
        app.Sources.Any(s => s.Kind is "UserStartMenu" or "CommonStartMenu" or "StoreApp" or AppEntry.SystemSourceKind);

    public Task<IReadOnlyList<AppEntry>> EnumerateAsync() => Sta.Run<IReadOnlyList<AppEntry>>(() =>
    {
        var result = new Dictionary<string, AppEntry>();
        dynamic links = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        try
        {
            foreach (var (root, sourceKind) in new[] { (Environment.GetFolderPath(Environment.SpecialFolder.Programs), "UserStartMenu"), (Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "CommonStartMenu") })
            {
                if (!Directory.Exists(root)) continue;
                foreach (var path in Directory.EnumerateFiles(root, "*.lnk", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = false }).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
                {
                    dynamic? shortcut = null;
                    try
                    {
                        shortcut = links.CreateShortcut(path);
                        string target = shortcut.TargetPath;
                        string arguments = shortcut.Arguments;
                        if (IsMaintenanceEntry(Path.GetFileNameWithoutExtension(path))) continue;
                        if (string.IsNullOrWhiteSpace(target) || (!target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !target.EndsWith(".msc", StringComparison.OrdinalIgnoreCase))) continue;
                        var id = AppIdentity.File(target, arguments);
                        var relative = Path.GetRelativePath(root, Path.GetDirectoryName(path)!);
                        var source = new AppSource(sourceKind, path, relative == "." ? [] : relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                        var entry = new AppEntry(id, Path.GetFileNameWithoutExtension(path), path, "Shortcut", target) { Sources = [source], IconLocation = (string)shortcut.IconLocation, HasDefaultShortcutArguments = HasDefaultArguments(arguments) };
                        if (result.TryGetValue(id, out var existing)) result[id] = existing with { Sources = [.. existing.Sources, source] };
                        else result.Add(id, entry);
                    }
                    catch (COMException ex) { throw new IOException("无法读取开始菜单快捷方式，保留上次目录。", ex); }
                    finally { if (shortcut is not null) Marshal.FinalReleaseComObject(shortcut); }
                }
            }
            ReadAppsFolder(result);
            AddSystemEntries(result);
        }
        finally { Marshal.FinalReleaseComObject(links); }
        return result.Values.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    });
    internal static void AddSystemEntries(Dictionary<string, AppEntry> result)
    {
        AddFolder("shell:MyComputerFolder", "This PC", ["此电脑", "我的电脑", "This PC", "My Computer"]);
        AddFolder("shell:RecycleBinFolder", "Recycle Bin", ["回收站", "Recycle Bin"]);

        var explorerPath = ExplorerPath;
        var explorerId = AppIdentity.File(explorerPath);
        var explorer = result.GetValueOrDefault(explorerId)
            ?? new AppEntry(explorerId, "File Explorer", explorerPath, "File", explorerPath);
        result[explorerId] = explorer with
        {
            RegisteredAppId = ExplorerAppId,
            Sources = [.. explorer.Sources, new(AppEntry.SystemSourceKind, explorerPath, [])],
            SearchKeywords = ["文件资源管理器", "File Explorer"]
        };

        void AddFolder(string target, string name, string[] keywords)
        {
            var id = AppIdentity.Hash(target);
            result[id] = new AppEntry(id, name, target, AppEntry.ShellFolderKind)
            {
                Sources = [new(AppEntry.SystemSourceKind, target, [])],
                SearchKeywords = keywords
            };
        }
    }

    internal static string? SystemNameKey(AppEntry app)
    {
        if (app.Id == AppIdentity.Hash("shell:MyComputerFolder")) return "ThisPc";
        if (app.Id == AppIdentity.Hash("shell:RecycleBinFolder")) return "RecycleBin";
        return app.Id == AppIdentity.File(ExplorerPath) ? "FileExplorer" : null;
    }

    private static void ReadAppsFolder(Dictionary<string, AppEntry> result)
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
        dynamic? folder = null, items = null;
        try
        {
            folder = shell.NameSpace("shell:AppsFolder");
            if (folder is null) throw new IOException("无法读取商店应用列表");
            items = folder.Items();
            var shortcuts = result.Values.Where(app => app.Location is not null)
                .ToLookup(app => app.Location!, StringComparer.OrdinalIgnoreCase);
            foreach (dynamic item in items)
            {
                try
                {
                    string target = item.Path;
                    string name = item.Name;
                    if (!target.Contains('!'))
                    {
                        // AppsFolder also exposes the effective ID for classic shortcuts
                        // whose own property store has no explicit AppUserModelID.
                        if (item.ExtendedProperty("System.Link.TargetParsingPath") is string path)
                            foreach (var app in shortcuts[path].Where(app => string.Equals(app.Name, name, StringComparison.OrdinalIgnoreCase)))
                                result[app.Id] = app with { RegisteredAppId = target };
                        continue;
                    }
                    if (string.IsNullOrWhiteSpace(name) || IsMaintenanceEntry(name)) continue;
                    string id = AppIdentity.Hash(target);
                    result.TryAdd(id, new AppEntry(id, name, target, "Shell") { Sources = [new("StoreApp", target, [])] });
                }
                finally { Marshal.FinalReleaseComObject(item); }
            }
        }
        finally
        {
            if (items is not null) Marshal.FinalReleaseComObject(items);
            if (folder is not null) Marshal.FinalReleaseComObject(folder);
            Marshal.FinalReleaseComObject(shell);
        }
    }
    private static bool HasDefaultArguments(string arguments) =>
        arguments.Trim() is "" or "--source-shortcut-location=start-menu";

    private static bool IsMaintenanceEntry(string name) => name.Contains("卸载") || name.Contains("Uninstall", StringComparison.OrdinalIgnoreCase);
    public static Task<AppEntry> DescribeManualAsync(string path) => Sta.Run(() =>
    {
        if (!path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) return new AppEntry(AppIdentity.File(path), Path.GetFileNameWithoutExtension(path), path, "File", path);
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        dynamic? shortcut = null;
        try
        {
            shortcut = shell.CreateShortcut(path);
            string target = shortcut.TargetPath, arguments = shortcut.Arguments;
            return new AppEntry(string.IsNullOrWhiteSpace(target) ? AppIdentity.File(path) : AppIdentity.File(target, arguments), Path.GetFileNameWithoutExtension(path), path, "Shortcut", target) { IconLocation = (string)shortcut.IconLocation, HasDefaultShortcutArguments = HasDefaultArguments(arguments) };
        }
        finally { if (shortcut is not null) Marshal.FinalReleaseComObject(shortcut); Marshal.FinalReleaseComObject(shell); }
    });
    public void Launch(AppEntry app)
    {
        if (app.Kind == AppEntry.ShellFolderKind)
        {
            var start = new ProcessStartInfo(ExplorerPath) { UseShellExecute = true };
            start.ArgumentList.Add(app.Target);
            Process.Start(start);
            return;
        }
        if (app.Kind != "Shell" && !File.Exists(app.Target)) throw new FileNotFoundException("应用或快捷方式已被移动，请刷新列表或重新添加。", app.Target);
        Process.Start(new ProcessStartInfo(app.Kind == "Shell" && !Path.IsPathRooted(app.Target) ? "shell:AppsFolder\\" + app.Target : app.Target) { UseShellExecute = true });
    }
}

public static class Sta
{
    public static Task<T> Run<T>(Func<T> work)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() => { try { completion.SetResult(work()); } catch (Exception ex) { completion.SetException(ex); } }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }
}


