using System.Diagnostics;
using System.Runtime.InteropServices;
using NcerLauncher.Core;

namespace NcerLauncher.Services;

public sealed class AppCatalog : IAppCatalog, IAppLauncher
{
    public Task<IReadOnlyList<AppEntry>> EnumerateAsync() => Sta.Run<IReadOnlyList<AppEntry>>(() =>
    {
        var result = new Dictionary<string, AppEntry>();
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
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
                        var entry = new AppEntry(id, Path.GetFileNameWithoutExtension(path), path, "Shortcut", target) { Sources = [source] };
                        if (result.TryGetValue(id, out var existing)) result[id] = existing with { Sources = [.. existing.Sources, source] };
                        else result.Add(id, entry);
                    }
                    catch (COMException ex) { throw new IOException("无法读取开始菜单快捷方式，保留上次目录。", ex); }
                    finally { if (shortcut is not null) Marshal.FinalReleaseComObject(shortcut); }
                }
            }
            dynamic folder = shell.NameSpace("shell:AppsFolder");
            if (folder is null) throw new IOException("无法读取 Windows 应用列表");
            dynamic items = folder.Items();
            try
            {
                foreach (dynamic item in items)
                {
                    try
                    {
                        string name = item.Name;
                        if (IsMaintenanceEntry(name)) continue;
                        string parsingName = item.Path;
                        string target = item.ExtendedProperty("System.Link.TargetParsingPath") as string ?? "";
                        if (target.Length > 0 && !target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !target.EndsWith(".msc", StringComparison.OrdinalIgnoreCase)) continue;
                        var id = string.IsNullOrEmpty(target) ? AppIdentity.Hash(parsingName) : AppIdentity.File(target);
                        if (!string.IsNullOrWhiteSpace(name))
                        {
                            var source = new AppSource("AppsFolder", parsingName, []);
                            if (result.TryGetValue(id, out var existing)) result[id] = existing with { Sources = [.. existing.Sources, source] };
                            else result.Add(id, new AppEntry(id, name, parsingName, "Shell", File.Exists(target) ? target : null) { Sources = [source] });
                        }
                    }
                    catch (Exception ex) when (ex is COMException or ArgumentException) { }
                    finally { Marshal.FinalReleaseComObject(item); }
                }
            }
            finally { Marshal.FinalReleaseComObject(items); Marshal.FinalReleaseComObject(folder); }
        }
        finally { Marshal.FinalReleaseComObject(shell); Marshal.FinalReleaseComObject(links); }
        return result.Values.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    });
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
            return new AppEntry(string.IsNullOrWhiteSpace(target) ? AppIdentity.File(path) : AppIdentity.File(target, arguments), Path.GetFileNameWithoutExtension(path), path, "Shortcut", target);
        }
        finally { if (shortcut is not null) Marshal.FinalReleaseComObject(shortcut); Marshal.FinalReleaseComObject(shell); }
    });
    public void Launch(AppEntry app)
    {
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
