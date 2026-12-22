using System.Reflection;

namespace Miso.Setup;

/// <summary>
/// The window icon, lifted from Miso's own exe at build time and embedded
/// as <c>app.ico</c>. Nine frames, 16 through 256, so the caption bar, the
/// taskbar and Alt-Tab all get a crisp one.
/// </summary>
internal static class AppIcon
{
    // Declared before Value: static fields initialise in order, and
    // Icon(Stream) keeps the stream alive for the life of the icon, so it must
    // not be disposed after construction.
    private static readonly MemoryStream? Blob = Open();

    public static readonly Icon Value = Load();

    private static MemoryStream? Open()
    {
        try
        {
            using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico");
            if (s is null) return null;

            var buffer = new MemoryStream();
            s.CopyTo(buffer);
            buffer.Position = 0;
            return buffer;
        }
        catch
        {
            return null;
        }
    }

    private static Icon Load()
    {
        if (Blob is null) return SystemIcons.Application;
        try { return new Icon(Blob); }
        catch { return SystemIcons.Application; }
    }
}
