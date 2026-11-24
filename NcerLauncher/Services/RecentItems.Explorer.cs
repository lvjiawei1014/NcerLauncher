using System.Runtime.InteropServices;

namespace NcerLauncher.Services;

internal static partial class RecentItems
{
    private const int ExplorerPinnedList = 0;
    private const int ExplorerFrequentList = 2;
    private const uint ExplorerReadLimit = 512;
    private static readonly Guid AutomaticListsClass = new("f0ae1542-f497-484b-a175-a20db09144ba");

    private static MenuEntries ReadExplorerMenu(bool includeHistory, uint frequentLimit)
    {
        try
        {
            var shell = CreateComObject(AutomaticListsClass);
            try
            {
                var lists = (IExplorerDestinationList)shell;
                lists.Initialize(AppCatalog.ExplorerAppId, 0, 0);
                var pinned = ReadExplorerGroup(lists, ExplorerPinnedList, ExplorerReadLimit, []);
                var frequent = includeHistory && frequentLimit > 0
                    ? ReadExplorerGroup(lists, ExplorerFrequentList, frequentLimit, pinned)
                    : [];
                return new([new(T("Pinned"), pinned, false), new(T("Frequent"), frequent, true)]);
            }
            finally { Marshal.ReleaseComObject(shell); }
        }
        catch (Exception ex) when (IsReadFailure(ex))
        {
            return ReadPublicExplorerMenu(includeHistory, frequentLimit);
        }
    }

    private static MenuEntries ReadPublicExplorerMenu(bool includeHistory, uint frequentLimit)
    {
        var frequent = new List<Destination>();
        if (includeHistory && frequentLimit > 0)
        {
            try { ReadAutomaticList(AppCatalog.ExplorerAppId, Frequent, frequentLimit, frequent); }
            catch (Exception ex) when (IsReadFailure(ex)) { }
        }
        return new([new(T("Frequent"), frequent, true)]);
    }

    private static List<Destination> ReadExplorerGroup(IExplorerDestinationList lists, int group, uint limit,
        IReadOnlyList<Destination> excluded)
    {
        var items = new List<Destination>();
        lists.GetList(group, ExplorerReadLimit, 1, typeof(IObjectArray).GUID, out var array);
        if (array is null) return items;
        try
        {
            array.GetCount(out uint count);
            for (uint index = 0; index < count && index < ExplorerReadLimit && items.Count < limit; index++)
            {
                if (ReadDestination(array, index, foldersOnly: true) is { } item &&
                    !excluded.Any(other => IsSameExplorerFolder(item, other)) &&
                    !items.Any(other => IsSameExplorerFolder(item, other)))
                    items.Add(item);
            }
        }
        finally { Marshal.ReleaseComObject(array); }
        return items;
    }

    private static bool IsSameExplorerFolder(Destination left, Destination right)
    {
        if (left.ItemIdList is { } leftId && right.ItemIdList is { } rightId &&
            leftId.AsSpan().SequenceEqual(rightId))
            return true;

        var leftPath = left.IconTarget ?? left.Path;
        var rightPath = right.IconTarget ?? right.Path;
        return leftPath is not null && rightPath is not null &&
            string.Equals(left.Arguments, right.Arguments, StringComparison.Ordinal) &&
            string.Equals(Path.TrimEndingDirectorySeparator(leftPath), Path.TrimEndingDirectorySeparator(rightPath),
                StringComparison.OrdinalIgnoreCase);
    }

    // Undocumented Windows Shell interface. Use only its read slots.
    // ABI reference: Open-Shell, Src/StartMenu/StartMenuDLL/JumpLists.cpp.
    [ComImport, Guid("e9c5ef8d-fd41-4f72-ba87-eb03bad5817c"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IExplorerDestinationList
    {
        void Initialize([MarshalAs(UnmanagedType.LPWStr)] string appId, nint shortcut, nint reserved);
        void HasList(out int hasList);
        void GetList(int group, uint count, uint flags, in Guid iid, [MarshalAs(UnmanagedType.Interface)] out IObjectArray? array);
    }
}
