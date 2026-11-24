using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace NcerLauncher.Services;

internal static partial class RecentItems
{
    private const int MaximumCustomFileSize = 1024 * 1024;
    private const int CustomCategory = 0;
    private const int KnownCategory = 1;
    private const int TasksCategory = 2;
    private const uint CategoryFooter = 0xbabffbab;

    private sealed record CustomGroup(MenuGroup Menu, uint? AutomaticCategory = null);

    private static List<CustomGroup>? ReadCustomList(string appId, bool includeRecent, uint limit)
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Microsoft", "Windows", "Recent", "CustomDestinations", CustomListName(appId));
        if (!File.Exists(path)) return null;
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        long size = file.Length;
        if (size is < 12 or > MaximumCustomFileSize) return null;
        var bytes = new byte[(int)size];
        file.ReadExactly(bytes);
        using var reader = new BinaryReader(new MemoryStream(bytes, writable: false));
        if (reader.ReadInt32() != 2) return null;
        int categoryCount = reader.ReadInt32();
        if (categoryCount is < 0 or > 128) return null;
        reader.ReadInt32();

        // Finish validating the container before surfacing its commands.
        var groups = new List<CustomGroup>();
        string? packagedAppId = appId.Contains('!') ? appId : null;
        for (int categoryIndex = 0; categoryIndex < categoryCount; categoryIndex++)
        {
            int category = reader.ReadInt32();
            string? heading = null;
            if (category == CustomCategory)
            {
                int length = reader.ReadUInt16() * 2;
                var title = reader.ReadBytes(length);
                if (title.Length != length) return null;
                heading = ResolveGroupTitle(Encoding.Unicode.GetString(title));
            }
            else if (category is not (KnownCategory or TasksCategory)) return null;

            int value = reader.ReadInt32();
            if (category == KnownCategory)
            {
                if (value is 1 or 2)
                {
                    uint list = value == 1 ? Frequent : Recent;
                    groups.Add(new(new(list == Frequent ? T("Frequent") : T("Recent"), [], IsHistory: true), list));
                }
            }
            else
            {
                if (value is < 0 or > 512) return null;
                bool isHistory = category != TasksCategory;
                var items = new List<Destination>();
                for (int entryIndex = 0; entryIndex < value; entryIndex++)
                {
                    if (new Guid(reader.ReadBytes(16)) != ShellLinkClass) return null;
                    int start = (int)reader.BaseStream.Position;
                    SkipShellLink(reader);
                    int length = (int)reader.BaseStream.Position - start;
                    if ((!isHistory || includeRecent && items.Count < limit) &&
                        ReadCustomLink(bytes.AsSpan(start, length).ToArray(), packagedAppId) is { } entry)
                        AddDistinct(items, entry);
                }
                if (items.Count > 0) groups.Add(new(new(isHistory ? heading : T("Tasks"), items, isHistory)));
            }
            if (reader.ReadUInt32() != CategoryFooter) return null;
        }
        if (reader.BaseStream.Position != reader.BaseStream.Length) return null;
        if (categoryCount == 1 && groups is [{ Menu.IsHistory: false }])
            groups.Insert(0, new(new(T("Recent"), [], IsHistory: true), Recent));
        return groups;
    }

    private static string? ResolveGroupTitle(string value)
    {
        string? title = NonEmpty(value.TrimEnd('\0').Trim());
        if (title?.StartsWith('@') != true) return title;
        var buffer = new StringBuilder(1024);
        return SHLoadIndirectString(title, buffer, buffer.Capacity, 0) == 0 ? NonEmpty(buffer.ToString()) : null;
    }

    // Shell Link sections and flags follow MS-SHLLINK. Parse only the framing;
    // Windows loads each bounded link and resolves its Shell properties.
    private static void SkipShellLink(BinaryReader reader)
    {
        const int headerSize = 76;
        if (reader.ReadInt32() != headerSize || new Guid(reader.ReadBytes(16)) != ShellLinkClass)
            throw new InvalidDataException("Invalid Jump List shortcut header.");

        uint flags = reader.ReadUInt32();
        Skip(reader, headerSize - 24);
        if ((flags & 1) != 0) Skip(reader, reader.ReadUInt16());
        if ((flags & 2) != 0) Skip(reader, reader.ReadInt32() - 4L);

        int characterSize = (flags & 0x80) != 0 ? 2 : 1;
        for (uint flag = 4; flag <= 64; flag <<= 1)
            if ((flags & flag) != 0) Skip(reader, reader.ReadUInt16() * characterSize);

        while (true)
        {
            uint blockSize = reader.ReadUInt32();
            if (blockSize < 4) return;
            if (blockSize < 8) throw new InvalidDataException("Invalid Jump List shortcut block.");
            Skip(reader, blockSize - 4);
        }
    }

    private static void Skip(BinaryReader reader, long count)
    {
        var stream = reader.BaseStream;
        if (count < 0 || count > stream.Length - stream.Position) throw new EndOfStreamException();
        stream.Position += count;
    }

    private static Destination? ReadCustomLink(byte[] bytes, string? packagedAppId)
    {
        try
        {
            var stream = SHCreateMemStream(bytes, (uint)bytes.Length);
            if (stream is null) return null;
            try
            {
                var shortcut = CreateComObject(ShellLinkClass);
                try
                {
                    ((IPersistStream)shortcut).Load(stream);
                    return ReadLink((IShellLink)shortcut, packagedAppId);
                }
                finally { Marshal.ReleaseComObject(shortcut); }
            }
            finally { Marshal.ReleaseComObject(stream); }
        }
        catch (Exception ex) when (IsReadFailure(ex)) { return null; }
    }

    private static string CustomListName(string appId)
    {
        const ulong polynomial = 0x92c64265d32139a4;
        ulong crc = ulong.MaxValue;
        foreach (byte value in Encoding.Unicode.GetBytes(appId.ToUpperInvariant()))
        {
            crc ^= value;
            for (int bit = 0; bit < 8; bit++)
                crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0 : polynomial);
        }
        return $"{crc:x}.customDestinations-ms";
    }

    [ComImport, Guid("00000109-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPersistStream
    {
        void GetClassID();
        void IsDirty();
        void Load([MarshalAs(UnmanagedType.Interface)] IStream stream);
    }

    [DllImport("shlwapi.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Interface)]
    private static extern IStream? SHCreateMemStream(byte[] data, uint length);
}
