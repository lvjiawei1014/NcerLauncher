using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using Microsoft.Win32;
using NcerLauncher.Core;

namespace NcerLauncher.Services;

internal static partial class RecentItems
{
    private const uint Recent = 0;
    private const uint Frequent = 1;
    private const uint FastPropertiesOnly = 0x8;
    private static readonly Guid UnknownInterface = new("00000000-0000-0000-c000-000000000046");
    private static uint RecentLimit => Registry.GetValue(
        @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced",
        "JumpListItems_Maximum", null) is int value ? (uint)Math.Clamp(value, 0, 512) : 10;
    private const uint UseItemIdList = 0x00000004;
    private const uint WaitForShell = 0x00000100;
    private const uint NoErrorDialog = 0x00000400;
    private static readonly Guid DocumentListsClass = new("86bec222-30f2-47e0-9f25-60d11cd75c28");
    private static readonly Guid ShellLinkClass = new("00021401-0000-0000-c000-000000000046");
    private static readonly Guid ActivationManagerClass = new("45ba127d-10a8-46ea-8ab7-56ea9078943c");
    private static readonly PropertyKey AppIdKey = new(new("9f4c2855-9f79-4b39-a8d0-e1d42de1d5f3"), 5);
    private static readonly PropertyKey ActivationContextKey = new(AppIdKey.Format, 20);
    private static readonly PropertyKey TitleKey = new(new("f29f85e0-4ff9-1068-ab91-08002b27b3d9"), 2);

    internal sealed record Destination(string Title, string? Path, byte[]? ItemIdList,
        string? Arguments = null, string? WorkingDirectory = null, int ShowCommand = 1, string? PackagedAppId = null,
        string? IconLocation = null, string? IconTarget = null, string? LogoUri = null);

    internal sealed record MenuGroup(string? Title, IReadOnlyList<Destination> Items, bool IsHistory);
    internal sealed record MenuEntries(IReadOnlyList<MenuGroup> Groups);

    internal static Task<MenuEntries> GetMenuAsync(AppEntry app) => Sta.Run(() => ReadMenu(app));

    internal static Task<bool> OpenAsync(Destination destination, nint owner, bool isRecent = true) => Sta.Run(() =>
    {
        if (isRecent && RecentItemsDisabled()) return false;
        if (destination.PackagedAppId is { } appId)
        {
            var activation = (IApplicationActivationManager)CreateComObject(ActivationManagerClass);
            try { activation.ActivateApplication(appId, destination.Arguments, 0, out _); }
            finally { Marshal.ReleaseComObject(activation); }
            return true;
        }
        var idList = destination.ItemIdList;
        nint buffer = idList is null ? 0 : Marshal.AllocCoTaskMem(idList.Length);
        try
        {
            if (idList is not null) Marshal.Copy(idList, 0, buffer, idList.Length);
            var info = new ShellExecuteInfo
            {
                Size = Marshal.SizeOf<ShellExecuteInfo>(),
                Mask = WaitForShell | NoErrorDialog | (buffer != 0 ? UseItemIdList : 0),
                Owner = owner,
                File = destination.Path,
                Parameters = destination.Arguments,
                Directory = destination.WorkingDirectory,
                Show = destination.ShowCommand,
                ItemIdList = buffer
            };
            if (!ShellExecuteEx(ref info)) throw new Win32Exception(Marshal.GetLastWin32Error());
            return true;
        }
        finally { Marshal.FreeCoTaskMem(buffer); }
    });

    private static bool RecentItemsDisabled()
    {
        const string policies = @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer";
        const string start = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
        using var settings = Registry.CurrentUser.OpenSubKey(start);
        using var userPolicy = Registry.CurrentUser.OpenSubKey(policies);
        using var machinePolicy = Registry.LocalMachine.OpenSubKey(policies);
        return settings?.GetValue("Start_TrackDocs") is 0 || HidesRecent(userPolicy) || HidesRecent(machinePolicy);
    }

    private static bool HidesRecent(RegistryKey? policy) =>
        policy?.GetValue("NoRecentDocsHistory") is 1 || policy?.GetValue("HideRecentJumplists") is 1;

    private static MenuEntries ReadMenu(AppEntry app)
    {
        bool includeRecent = !RecentItemsDisabled();
        if (ResolveAppId(app) is not { } appId) return new([]);

        uint limit = RecentLimit;
        if (string.Equals(appId, AppCatalog.ExplorerAppId, StringComparison.OrdinalIgnoreCase))
            return ReadExplorerMenu(includeRecent, limit);

        List<CustomGroup>? custom = null;
        try { custom = ReadCustomList(appId, includeRecent, limit); }
        catch (Exception ex) when (IsReadFailure(ex)) { }
        custom ??= [new(new(T("Recent"), [], IsHistory: true), Recent)];

        var groups = new List<MenuGroup>(custom.Count);
        foreach (var group in custom)
        {
            if (group.AutomaticCategory is not { } category)
            {
                groups.Add(group.Menu);
                continue;
            }
            if (!includeRecent || limit == 0) continue;

            var items = new List<Destination>();
            try { ReadAutomaticList(appId, category, limit, items); }
            catch (Exception ex) when (IsReadFailure(ex)) { }
            if (items.Count > 0) groups.Add(group.Menu with { Items = items });
        }

        // Windows puts tasks below its destination groups.
        return new(groups.OrderByDescending(group => group.IsHistory).ToArray());
    }

    private static void ReadAutomaticList(string appId, uint category, uint limit, List<Destination> items)
    {
        var lists = (IApplicationDocumentLists)CreateComObject(DocumentListsClass);
        try
        {
            lists.SetAppID(appId);
            lists.GetList(category, limit, typeof(IObjectArray).GUID, out var array);
            if (array is null) return;
            try
            {
                array.GetCount(out uint count);
                for (uint index = 0; index < Math.Min(count, limit) && items.Count < limit; index++)
                {
                    if (ReadDestination(array, index, foldersOnly: appId == AppCatalog.ExplorerAppId) is { } item)
                        AddDistinct(items, item);
                }
            }
            finally { Marshal.ReleaseComObject(array); }
        }
        finally { Marshal.ReleaseComObject(lists); }
    }

    internal static bool IsReadFailure(Exception ex) =>
        ex is COMException or InvalidCastException or IOException or InvalidDataException or ArgumentException
            or UnauthorizedAccessException or System.Security.SecurityException;

    private static void AddDistinct(List<Destination> items, Destination candidate)
    {
        if (!items.Any(item => item.Path == candidate.Path && item.Arguments == candidate.Arguments &&
            item.PackagedAppId == candidate.PackagedAppId &&
            (item.ItemIdList is null
                ? candidate.ItemIdList is null
                : candidate.ItemIdList is not null && item.ItemIdList.AsSpan().SequenceEqual(candidate.ItemIdList))))
            items.Add(candidate);
    }

    private static string? ResolveAppId(AppEntry app)
    {
        var executable = app.Kind == "File" ? app.Target : app.Location;
        if (string.Equals(executable, AppCatalog.ExplorerPath, StringComparison.OrdinalIgnoreCase))
            return AppCatalog.ExplorerAppId;
        if (app.Kind == "Shell" && app.Sources.Any(source => source.Kind == "StoreApp"))
            return app.Target;
        if (app.Kind == "File") return app.RegisteredAppId ?? KnownAppId(Path.GetFileName(app.Target));
        if (app.Kind != "Shortcut") return null;

        var shortcut = CreateComObject(ShellLinkClass);
        try
        {
            ((IPersistFile)shortcut).Load(app.Target, 0);
            return ReadProperty(shortcut, AppIdKey) ?? app.RegisteredAppId ?? KnownAppId(Path.GetFileName(app.Location));
        }
        finally { Marshal.ReleaseComObject(shortcut); }
    }

    // VS Code sets its AppUserModelID at runtime and may omit it from the shortcut.
    private static string? KnownAppId(string? executable) => executable?.ToLowerInvariant() switch
    {
        "code.exe" => "Microsoft.VisualStudioCode",
        "code - insiders.exe" => "Microsoft.VisualStudioCodeInsiders",
        _ => null
    };

    private static Destination? ReadDestination(IObjectArray array, uint index, bool foldersOnly = false)
    {
        try
        {
            // Request IUnknown once. Asking GetAt for an unsupported interface can
            // surface E_NOINTERFACE as InvalidCastException in the CLR marshaler.
            array.GetAt(index, UnknownInterface, out var item);
            if (item is null) return null;
            try
            {
                if (item is IShellLink link)
                {
                    if (!foldersOnly) return ReadLink(link);
                    link.GetIDList(out nint target);
                    try
                    {
                        if (!IsShellFolder(target)) return null;
                        var destination = ReadLink(link);
                        return destination is null ? null : destination with
                        {
                            Path = null,
                            ItemIdList = CopyItemIdList(target),
                            IconTarget = destination.Path
                        };
                    }
                    finally { Marshal.FreeCoTaskMem(target); }
                }
                if (item is not IShellItem shellItem) return null;

                shellItem.GetDisplayName(0, out var displayName);
                Marshal.ThrowExceptionForHR(SHGetIDListFromObject(shellItem, out nint idList));
                try
                {
                    if (foldersOnly && !IsShellFolder(idList)) return null;
                    string? title = NonEmpty(displayName);
                    if (title is null || Uri.TryCreate(title, UriKind.Absolute, out var url) && url.Scheme is "http" or "https")
                        title = ReadShellItemTitle(idList) ?? title;
                    string? iconTarget = null;
                    try { shellItem.GetDisplayName(0x80028000, out iconTarget); } // SIGDN_FILESYSPATH
                    catch (Exception ex) when (IsReadFailure(ex)) { }
                    if (title is null || CopyItemIdList(idList) is not { } bytes) return null;
                    return new Destination(title, null, bytes, IconLocation: ShellIconLocation(idList), IconTarget: iconTarget);
                }
                finally { Marshal.FreeCoTaskMem(idList); }
            }
            finally { Marshal.ReleaseComObject(item); }
        }
        catch (Exception ex) when (IsReadFailure(ex)) { return null; }
    }

    private static bool IsShellFolder(nint idList)
    {
        const uint pidlAttributesSpecified = 0x8 | 0x800 | 0x20000;
        const uint folder = 0x20000000;
        if (idList == 0) return false;
        var info = new ShellFileInfo { Attributes = folder };
        return SHGetFileInfoW(idList, 0, ref info, (uint)Marshal.SizeOf<ShellFileInfo>(), pidlAttributesSpecified) != 0
            && (info.Attributes & folder) != 0;
    }

    private static string? ReadShellItemTitle(nint idList)
    {
        if (idList == 0) return null;
        try
        {
            Marshal.ThrowExceptionForHR(SHGetPropertyStoreFromIDList(idList, FastPropertiesOnly,
                typeof(IPropertyStore).GUID, out var properties));
            try { return ReadProperty(properties, TitleKey); }
            finally { Marshal.ReleaseComObject(properties); }
        }
        catch (Exception ex) when (IsReadFailure(ex)) { return null; }
    }

    private static string? ShellIconLocation(nint idList)
    {
        const uint pidlAndIconLocation = 0x8 | 0x1000;
        var info = new ShellFileInfo();
        return SHGetFileInfoW(idList, 0, ref info, (uint)Marshal.SizeOf<ShellFileInfo>(), pidlAndIconLocation) != 0
            && !string.IsNullOrWhiteSpace(info.DisplayName) ? $"{info.DisplayName},{info.IconIndex}" : null;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShellFileInfo
    {
        public nint Icon;
        public int IconIndex;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string TypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint SHGetFileInfoW(nint pidl, uint attributes, ref ShellFileInfo info, uint size, uint flags);

    private static Destination? ReadLink(IShellLink link, string? packagedAppId = null)
    {
        var buffer = new StringBuilder(32768);
        string? title = ReadProperty(link, new PropertyKey(AppIdKey.Format, 27)) ?? ReadProperty(link, TitleKey);
        if (title?.StartsWith('@') == true && SHLoadIndirectString(title, buffer, buffer.Capacity, 0) == 0)
            title = NonEmpty(buffer.ToString()) ?? title;
        buffer.Clear();
        string? iconLocation = link.GetIconLocation(buffer, buffer.Capacity, out int iconIndex) == 0 && buffer.Length > 0
            ? $"{buffer},{iconIndex}" : null;
        buffer.Clear();
        link.GetDescription(buffer, buffer.Capacity);
        string? description = NonEmpty(buffer.ToString());
        if (packagedAppId is not null &&
            string.Equals(ReadProperty(link, AppIdKey), packagedAppId, StringComparison.OrdinalIgnoreCase) &&
            ReadProperty(link, ActivationContextKey) is { } activationContext)
            return (title ?? description) is { } packagedTitle
                ? new Destination(packagedTitle, null, null, activationContext, PackagedAppId: packagedAppId,
                    IconLocation: iconLocation, LogoUri: ReadProperty(link, new PropertyKey(AppIdKey.Format, 29)))
                : null;

        buffer.Clear();
        int result = link.GetPath(buffer, buffer.Capacity, 0, 0);
        string? path = result == 0 ? NonEmpty(buffer.ToString()) : null;
        byte[]? idList = null;
        if (path is null || title is null)
        {
            link.GetIDList(out nint pointer);
            try
            {
                if (title is null && pointer != 0 && SHGetNameFromIDList(pointer, 0, out var displayName) == 0)
                    title = NonEmpty(displayName);
                if (path is null) idList = CopyItemIdList(pointer);
            }
            finally { Marshal.FreeCoTaskMem(pointer); }
            if (idList is null && path is null) return null;
        }
        title ??= description ?? NonEmpty(System.IO.Path.GetFileName(path));
        if (title is null) return null;

        buffer.Clear();
        link.GetArguments(buffer, buffer.Capacity);
        string? arguments = NonEmpty(buffer.ToString());
        buffer.Clear();
        link.GetWorkingDirectory(buffer, buffer.Capacity);
        link.GetShowCmd(out int showCommand);
        return new Destination(title, path, idList, arguments, NonEmpty(buffer.ToString()), showCommand, IconLocation: iconLocation);
    }

    private static byte[]? CopyItemIdList(nint pointer)
    {
        if (pointer == 0) return null;
        var bytes = new byte[ILGetSize(pointer)];
        Marshal.Copy(pointer, bytes, 0, bytes.Length);
        return bytes;
    }

    private static string? ReadProperty(object source, PropertyKey key)
    {
        if (source is not IPropertyStore store) return null;
        store.GetValue(key, out var value);
        try
        {
            return value.StringPointer == 0 ? null : value.Type switch
            {
                8 => NonEmpty(Marshal.PtrToStringBSTR(value.StringPointer)),
                31 => NonEmpty(Marshal.PtrToStringUni(value.StringPointer)),
                _ => null
            };
        }
        finally { PropVariantClear(ref value); }
    }

    private static string? NonEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
    private static object CreateComObject(Guid clsid) => Activator.CreateInstance(Type.GetTypeFromCLSID(clsid, true)!)!;

    [ComImport, Guid("2e941141-7f97-4756-ba1d-9decde894a3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IApplicationActivationManager
    {
        void ActivateApplication([MarshalAs(UnmanagedType.LPWStr)] string appId,
            [MarshalAs(UnmanagedType.LPWStr)] string? arguments, uint options, out uint processId);
    }

    [ComImport, Guid("3c594f9f-9f30-47a1-979a-c9e83d3d0a06"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IApplicationDocumentLists
    {
        void SetAppID([MarshalAs(UnmanagedType.LPWStr)] string appId);
        void GetList(uint listType, uint count, in Guid iid, [MarshalAs(UnmanagedType.Interface)] out IObjectArray? array);
    }

    [ComImport, Guid("92ca9dcd-5622-4bba-a805-5e9f541bd8c9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IObjectArray
    {
        void GetCount(out uint count);
        void GetAt(uint index, in Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object? item);
    }

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        // Unused vtable slots preceding GetDisplayName.
        void BindToHandler();
        void GetParent();
        void GetDisplayName(uint displayNameType, [MarshalAs(UnmanagedType.LPWStr)] out string title);
    }

    [ComImport, Guid("000214f9-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLink
    {
        [PreserveSig] int GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int capacity, nint findData, uint flags);
        void GetIDList(out nint idList);
        void SetIDList();
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder description, int capacity);
        void SetDescription();
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder directory, int capacity);
        void SetWorkingDirectory();
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder arguments, int capacity);
        void SetArguments();
        void GetHotkey();
        void SetHotkey();
        void GetShowCmd(out int command);
        void SetShowCmd();
        [PreserveSig] int GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder location, int capacity, out int index);
    }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        void GetCount();
        void GetAt();
        void GetValue(in PropertyKey key, out PropVariant value);
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct PropertyKey(Guid Format, uint Id);

    // PROPVARIANT occupies 24 bytes on the launcher's x64 target.
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PropVariant
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public nint StringPointer;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShellExecuteInfo
    {
        public int Size;
        public uint Mask;
        public nint Owner;
        public string? Verb, File, Parameters, Directory;
        public int Show;
        public nint Instance, ItemIdList;
        public string? Class;
        public nint ClassKey;
        public uint HotKey;
        public nint IconOrMonitor, Process;
    }

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHLoadIndirectString(string source, StringBuilder destination, int capacity, nint reserved);

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int PropVariantClear(ref PropVariant value);

    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern int SHGetIDListFromObject([MarshalAs(UnmanagedType.IUnknown)] object source, out nint idList);

    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern int SHGetPropertyStoreFromIDList(nint idList, uint flags, in Guid iid,
        [MarshalAs(UnmanagedType.Interface)] out IPropertyStore properties);

    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern int SHGetNameFromIDList(nint pidl, uint displayNameType,
        [MarshalAs(UnmanagedType.LPWStr)] out string displayName);

    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern int ILGetSize(nint idList);

    [DllImport("shell32.dll", EntryPoint = "ShellExecuteExW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShellExecuteEx(ref ShellExecuteInfo info);
}
