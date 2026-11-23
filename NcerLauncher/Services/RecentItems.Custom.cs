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

    private static uint? ReadCustomList(string appId, bool includeRecent, uint limit,
        List<Destination> tasks, List<Destination> recent)
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Microsoft", "Windows", "Recent", "CustomDestinations", CustomListName(appId));
        if (!File.Exists(path)) return Recent;
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        long size = file.Length;
        if (size is < 12 or > MaximumCustomFileSize) return Recent;
        var bytes = new byte[(int)size];
        file.ReadExactly(bytes);
        using var reader = new BinaryReader(new MemoryStream(bytes, writable: false));
        if (reader.ReadInt32() != 2) return Recent;
        int categoryCount = reader.ReadInt32();
        if (categoryCount is < 0 or > 128) return Recent;
        reader.ReadInt32();

        // Finish validating the container before surfacing its commands.
        var customTasks = new List<Destination>();
        var customRecent = new List<Destination>();
        uint? automaticCategory = null;
        string? packagedAppId = appId.Contains('!') ? appId : null;
        for (int categoryIndex = 0; categoryIndex < categoryCount; categoryIndex++)
        {
            int category = reader.ReadInt32();
            if (category == CustomCategory) Skip(reader, reader.ReadUInt16() * 2);
            else if (category is not (KnownCategory or TasksCategory)) return Recent;

            int value = reader.ReadInt32();
            if (category == KnownCategory) automaticCategory = value switch { 1 => 1u, 2 => Recent, _ => null };
            else
            {
                if (value is < 0 or > 512) return Recent;
                var destinations = category == TasksCategory ? customTasks : customRecent;
                for (int entryIndex = 0; entryIndex < value; entryIndex++)
                {
                    if (new Guid(reader.ReadBytes(16)) != ShellLinkClass) return Recent;
                    int start = (int)reader.BaseStream.Position;
                    SkipShellLink(reader);
                    int length = (int)reader.BaseStream.Position - start;
                    if ((category == TasksCategory || includeRecent && destinations.Count < limit) &&
                        ReadCustomLink(bytes.AsSpan(start, length).ToArray(), packagedAppId) is { } entry)
                        AddDistinct(destinations, entry);
                }
            }
            if (reader.ReadUInt32() != CategoryFooter) return Recent;
        }
        if (reader.BaseStream.Position != reader.BaseStream.Length) return Recent;
        tasks.AddRange(customTasks);
        recent.AddRange(customRecent);
        return categoryCount == 1 && customTasks.Count > 0 ? Recent : automaticCategory;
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
