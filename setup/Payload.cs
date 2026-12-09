using System.IO.Compression;

namespace Miso.Setup;

/// <summary>
/// The install payload, carried inside the setup executable.
///
/// <see cref="Extract"/> unpacks it once per run into a temp folder: the four
/// hosted files plus wwwroot. The temp copy is deleted when the wizard exits,
/// so nothing is left behind if the install is cancelled half way.
///
/// <see cref="ExtractShell"/> does the same for NotchPixel itself, when the
/// setup was built with a shell inside it and there is no install to add the
/// pet to. It unpacks straight into the chosen folder.
/// </summary>
internal static class Payload
{
    private const string ResourceName = "payload.zip";
    private const string ShellResource = "shell.zip";

    private static string? _dir;

    /// <summary>True when this setup carries NotchPixel as well as the pet.</summary>
    public static bool HasShell =>
        typeof(Payload).Assembly.GetManifestResourceInfo(ShellResource) is not null;

    /// <summary>Unpacks the bundled NotchPixel into <paramref name="folder"/>.</summary>
    public static void ExtractShell(string folder, Action<string> log)
    {
        var asm = typeof(Payload).Assembly;
        using var stream = asm.GetManifestResourceStream(ShellResource)
            ?? throw new InstallException(
                "This setup does not carry Miso. Point it at an existing install.");

        Directory.CreateDirectory(folder);

        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);

        var count = 0;
        foreach (var entry in zip.Entries)
        {
            var rel = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
            var dest = Path.GetFullPath(Path.Combine(folder, rel));

            if (!dest.StartsWith(Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase))
                continue; // a zip entry that escapes the folder is not a file to write

            if (entry.Name.Length == 0)
            {
                Directory.CreateDirectory(dest);
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            entry.ExtractToFile(dest, overwrite: true);
            count++;
        }

        log($"  Miso installed ({count} files)");
    }

    public static string Extract()
    {
        if (_dir is not null && Directory.Exists(_dir)) return _dir;

        var asm = typeof(Payload).Assembly;
        using var stream = asm.GetManifestResourceStream(ResourceName)
            ?? throw new InstallException(
                "The setup payload is missing from this executable. Download the setup again.");

        var dir = Path.Combine(Path.GetTempPath(), "miso-pet-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);

        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        zip.ExtractToDirectory(dir, overwriteFiles: true);

        _dir = dir;
        return dir;
    }

    public static void Cleanup()
    {
        if (_dir is null) return;

        try
        {
            if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
        }
        catch
        {
            // A locked file in the temp folder is not worth failing the run for;
            // the next setup writes its own folder.
        }

        _dir = null;
    }
}
