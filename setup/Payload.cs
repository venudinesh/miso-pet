using System.IO.Compression;
using Miso.Patch;

namespace Miso.Setup;

/// <summary>Where the app files come from, in priority order.</summary>
internal static class Payload
{
    /// <summary>Signature of the end-of-central-directory record.</summary>
    private const uint Eocd = 0x06054B50;

    /// <summary>
    /// Finds a usable Miso payload. <paramref name="explicitDir"/> wins when
    /// given (command line or the wizard's folder picker), then anything sitting
    /// beside the installer, then a payload appended to the installer itself,
    /// then a Store install.
    /// </summary>
    public static (string? Dir, string Origin) Locate(string? explicitDir, string explicitOrigin = "given on the command line")
    {
        if (!string.IsNullOrWhiteSpace(explicitDir))
        {
            string d = Path.GetFullPath(explicitDir);
            return Patcher.Inspect(d).Usable
                ? (d, explicitOrigin)
                : (null, $"'{d}' is not a Miso folder");
        }

        string here = AppContext.BaseDirectory;

        foreach (string name in new[] { "payload", "Miso_app", "app", "Miso" })
        {
            string d = Path.Combine(here, name);
            if (Patcher.Inspect(d).Usable) return (d, $"'{name}' beside the installer");
        }

        // One level up covers the common "run it from a bin folder" layout.
        string parent = Path.GetFullPath(Path.Combine(here, ".."));
        foreach (string name in new[] { "payload", "Miso_app" })
        {
            string d = Path.Combine(parent, name);
            if (Patcher.Inspect(d).Usable) return (d, $"'{name}' one level up");
        }

        if (HasBundledPayload(Environment.ProcessPath))
            return (null, "bundled inside this installer");

        var store = FindStoreInstall();
        if (store is not null) return (store, "installed copy in WindowsApps");

        return (null, "nothing found");
    }

    /// <summary>Unpacks an appended payload archive into <paramref name="target"/>.</summary>
    public static void ExtractBundled(string target, Action<string>? log = null)
    {
        string exe = Environment.ProcessPath
            ?? throw new InvalidOperationException("cannot resolve the installer path");

        long offset = BundledOffset(exe);
        if (offset <= 0) throw new InvalidOperationException("no bundled payload in this installer");

        if (Directory.Exists(target)) Directory.Delete(target, recursive: true);
        Directory.CreateDirectory(target);

        using var file = new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
        using var slice = new OffsetStream(file, offset);
        using var zip = new ZipArchive(slice, ZipArchiveMode.Read);

        int n = 0;
        foreach (var entry in zip.Entries)
        {
            if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\')) continue;

            // Zip-slip guard: the resolved path must stay under the target.
            string dest = Path.GetFullPath(Path.Combine(target, entry.FullName));
            if (!dest.StartsWith(Path.GetFullPath(target) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("payload entry escapes the target folder: " + entry.FullName);

            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            entry.ExtractToFile(dest, overwrite: true);

            if (++n % 64 == 0) log?.Invoke($"  {n} files unpacked");
        }

        log?.Invoke($"  {n} files unpacked");
    }

    public static bool HasBundledPayload(string? exePath)
    {
        try { return !string.IsNullOrEmpty(exePath) && BundledOffset(exePath!) > 0; }
        catch { return false; }
    }

    /// <summary>Byte offset where the appended archive starts, or -1.</summary>
    private static long BundledOffset(string exePath)
    {
        using var fs = new FileStream(exePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        long len = fs.Length;
        if (len < 22) return -1;

        int window = (int)Math.Min(len, 66_000);
        var tail = new byte[window];
        fs.Seek(len - window, SeekOrigin.Begin);
        fs.ReadExactly(tail);

        for (int i = window - 22; i >= 0; i--)
        {
            if (BitConverter.ToUInt32(tail, i) != Eocd) continue;

            int cdSize = BitConverter.ToInt32(tail, i + 12);
            int cdOffset = BitConverter.ToInt32(tail, i + 16);
            long eocdAbs = len - window + i;
            long start = eocdAbs - cdSize - cdOffset;

            if (start > 0 && start < eocdAbs) return start;
        }

        return -1;
    }

    /// <summary>Best-effort scan of the Store package folder. Denied on most boxes.</summary>
    private static string? FindStoreInstall()
    {
        string root = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps");

        try
        {
            if (!Directory.Exists(root)) return null;

            foreach (string dir in Directory.EnumerateDirectories(root, "*Miso*"))
                if (Patcher.Inspect(dir).Usable) return dir;
        }
        catch (UnauthorizedAccessException) { /* ACL-locked, expected */ }
        catch (IOException) { /* same */ }

        return null;
    }

    /// <summary>Read-only window onto a file that starts at an arbitrary offset.</summary>
    private sealed class OffsetStream(Stream inner, long offset) : Stream
    {
        private long _pos;

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => inner.Length - offset;

        public override long Position
        {
            get => _pos;
            set => _pos = value;
        }

        public override int Read(byte[] buffer, int offsetInBuffer, int count)
        {
            long left = Length - _pos;
            if (left <= 0) return 0;
            if (count > left) count = (int)left;

            inner.Position = offset + _pos;
            int read = inner.Read(buffer, offsetInBuffer, count);
            _pos += read;
            return read;
        }

        public override long Seek(long delta, SeekOrigin origin)
        {
            _pos = origin switch
            {
                SeekOrigin.Begin => delta,
                SeekOrigin.Current => _pos + delta,
                SeekOrigin.End => Length + delta,
                _ => throw new ArgumentOutOfRangeException(nameof(origin)),
            };
            return _pos;
        }

        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offsetInBuffer, int count) => throw new NotSupportedException();
    }
}
