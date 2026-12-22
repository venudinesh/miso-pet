using System.Runtime.InteropServices;

// Pulls the RT_GROUP_ICON out of a PE file and writes a real multi-size .ico.
//
//   IconDump <exe> <out.ico>
//
// System.Drawing.Icon.ExtractAssociatedIcon only hands back 32x32; the group
// resource still has every size the app shipped, including the 256x256 PNG
// frame Explorer uses for large thumbnails.

internal static class Program
{
    private static int Main(string[] args)
    {
        if (args.Length < 2)
        {
            Console.Error.WriteLine("usage: IconDump <exe> <out.ico>");
            return 2;
        }

        string exe = Path.GetFullPath(args[0]);
        string outPath = Path.GetFullPath(args[1]);

        IntPtr module = LoadLibraryExW(exe, IntPtr.Zero, LoadLibraryFlags.AsDataFile | LoadLibraryFlags.AsImageResource);
        if (module == IntPtr.Zero)
        {
            Console.Error.WriteLine("cannot load " + exe);
            return 1;
        }

        try
        {
            var groups = new List<IntPtr>();
            EnumResourceNamesW(module, RT_GROUP_ICON, (h, t, name, p) =>
            {
                groups.Add(name);
                return true;
            }, IntPtr.Zero);

            if (groups.Count == 0)
            {
                Console.Error.WriteLine("no RT_GROUP_ICON in " + exe);
                return 1;
            }

            byte[] group = ReadResource(module, RT_GROUP_ICON, groups[0])
                ?? throw new InvalidOperationException("group resource unreadable");

            // GRPICONDIR: reserved(2) type(2) count(2), then count * GRPICONDIRENTRY(14)
            int count = BitConverter.ToUInt16(group, 4);
            var entries = new List<(int Width, int Height, byte ColourCount, byte Reserved,
                                    ushort Planes, ushort BitCount, uint Bytes, ushort Id)>(count);

            for (int i = 0; i < count; i++)
            {
                int at = 6 + i * 14;
                entries.Add((
                    group[at],
                    group[at + 1],
                    group[at + 2],
                    group[at + 3],
                    BitConverter.ToUInt16(group, at + 4),
                    BitConverter.ToUInt16(group, at + 6),
                    BitConverter.ToUInt32(group, at + 8),
                    BitConverter.ToUInt16(group, at + 12)));
            }

            var images = new List<byte[]>(count);
            foreach (var e in entries)
            {
                byte[]? blob = ReadResource(module, RT_ICON, (IntPtr)e.Id);
                if (blob is null) throw new InvalidOperationException($"RT_ICON {e.Id} missing");
                images.Add(blob);
            }

            Write(outPath, entries, images);

            Console.WriteLine($"{Path.GetFileName(exe)}  {groups.Count} group(s), {count} image(s)");
            for (int i = 0; i < entries.Count; i++)
            {
                int w = entries[i].Width == 0 ? 256 : entries[i].Width;
                int h = entries[i].Height == 0 ? 256 : entries[i].Height;
                Console.WriteLine($"  {w}x{h}  {entries[i].BitCount} bpp  {images[i].Length} bytes");
            }
            Console.WriteLine("wrote " + outPath);
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("failed: " + ex.Message);
            return 1;
        }
        finally
        {
            FreeLibrary(module);
        }
    }

    /// <summary>ICONDIR + ICONDIRENTRY[] + the raw image blobs, in order.</summary>
    private static void Write(
        string path,
        List<(int Width, int Height, byte ColourCount, byte Reserved, ushort Planes, ushort BitCount, uint Bytes, ushort Id)> entries,
        List<byte[]> images)
    {
        int header = 6 + entries.Count * 16;
        int offset = header;

        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        using var w = new BinaryWriter(fs);

        w.Write((ushort)0);                 // reserved
        w.Write((ushort)1);                 // type: icon
        w.Write((ushort)entries.Count);

        var offsets = new int[entries.Count];
        for (int i = 0; i < entries.Count; i++)
        {
            offsets[i] = offset;
            offset += images[i].Length;
        }

        for (int i = 0; i < entries.Count; i++)
        {
            var e = entries[i];
            w.Write((byte)e.Width);
            w.Write((byte)e.Height);
            w.Write(e.ColourCount);
            w.Write(e.Reserved);
            w.Write(e.Planes);
            w.Write(e.BitCount);
            w.Write((uint)images[i].Length);
            w.Write((uint)offsets[i]);
        }

        foreach (var image in images) w.Write(image);
    }

    private static byte[]? ReadResource(IntPtr module, IntPtr type, IntPtr name)
    {
        IntPtr res = FindResourceW(module, name, type);
        if (res == IntPtr.Zero) return null;

        uint size = SizeofResource(module, res);
        IntPtr data = LoadResource(module, res);
        if (data == IntPtr.Zero || size == 0) return null;

        IntPtr ptr = LockResource(data);
        if (ptr == IntPtr.Zero) return null;

        var buffer = new byte[size];
        Marshal.Copy(ptr, buffer, 0, (int)size);
        return buffer;
    }

    private static readonly IntPtr RT_ICON = new(3);
    private static readonly IntPtr RT_GROUP_ICON = new(14);

    [Flags]
    private enum LoadLibraryFlags : uint
    {
        AsImageResource = 0x20,
        AsDataFile = 0x02,
    }

    private delegate bool EnumResNameProc(IntPtr module, IntPtr type, IntPtr name, IntPtr param);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadLibraryExW(string path, IntPtr file, LoadLibraryFlags flags);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool FreeLibrary(IntPtr module);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool EnumResourceNamesW(IntPtr module, IntPtr type, EnumResNameProc proc, IntPtr param);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindResourceW(IntPtr module, IntPtr name, IntPtr type);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint SizeofResource(IntPtr module, IntPtr resource);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LoadResource(IntPtr module, IntPtr resource);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LockResource(IntPtr data);
}
