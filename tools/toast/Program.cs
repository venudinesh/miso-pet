using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

// Sends a real Windows toast under a private AppUserModelID.
//
// Windows only accepts a toast from an unpackaged process when some Start-menu
// shortcut carries the same AUMID, so the first run writes one next to the
// existing Miso shortcut and stamps the AUMID onto it through the
// shortcut's property store. Nothing is installed and nothing is registered.

internal static class Program
{
    private const string Aumid = "Bench.Miso.Toast";
    private const string Target = "Miso.exe";

    private static int Main(string[] args)
    {
        string title = args.Length > 0 ? args[0] : "Miso test";
        string body = args.Length > 1 ? args[1] : "If the island shows this, mirroring is on.";

        try
        {
            EnsureShortcut();

            var xml = new XmlDocument();
            xml.LoadXml($"""
                <toast>
                  <visual>
                    <binding template="ToastGeneric">
                      <text>{Escape(title)}</text>
                      <text>{Escape(body)}</text>
                    </binding>
                  </visual>
                </toast>
                """);

            ToastNotificationManager.CreateToastNotifier(Aumid).Show(new ToastNotification(xml));
            Console.WriteLine("shown");
            return 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine("failed: " + ex.GetType().Name + " 0x" + ex.HResult.ToString("X8") + " " + ex.Message);
            return 1;
        }
    }

    private static string Escape(string s) =>
        s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");

    /// <summary>Start-menu shortcut carrying <see cref="Aumid"/> in its property store.</summary>
    private static void EnsureShortcut()
    {
        string folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            @"Microsoft\Windows\Start Menu\Programs");
        string lnk = Path.Combine(folder, "Miso Toast.lnk");

        string exe = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            @"Programs\Miso\Miso.exe");

        // Any executable works as the shortcut target; the AUMID is what Windows
        // matches against when the toast is raised.
        string target = File.Exists(exe) ? exe : Environment.ProcessPath!;

        var link = (IShellLinkW)new ShellLink();
        link.SetPath(target);
        link.SetArguments("");
        link.SetWorkingDirectory(Path.GetDirectoryName(target)!);
        link.SetIconLocation(target, 0);

        var store = (IPropertyStore)link;
        var key = new PropertyKey(new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), 5); // PKEY_AppUserModel_ID
        var value = PropVariant.FromString(Aumid);
        store.SetValue(ref key, ref value);
        store.Commit();

        ((IPersistFile)link).Save(lnk, true);
        Marshal.ReleaseComObject(link);
    }
}

// ---------------------------------------------------------------- interop

[StructLayout(LayoutKind.Sequential, Pack = 4)]
internal struct PropertyKey(Guid formatId, uint propertyId)
{
    public Guid FormatId = formatId;
    public uint PropertyId = propertyId;
}

[StructLayout(LayoutKind.Explicit)]
internal struct PropVariant
{
    [FieldOffset(0)] public ushort VariantType;
    [FieldOffset(8)] public IntPtr Pointer;

    private const ushort VtLpwStr = 31;

    public static PropVariant FromString(string s) => new()
    {
        VariantType = VtLpwStr,
        Pointer = Marshal.StringToCoTaskMemUni(s),
    };
}

[ComImport, Guid("00021401-0000-0000-C000-000000000046")]
internal class ShellLink;

[ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
internal interface IShellLinkW
{
    void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszFile, int cch, IntPtr pfd, uint fFlags);
    void GetIDList(out IntPtr ppidl);
    void SetIDList(IntPtr pidl);
    void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszName, int cch);
    void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
    void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszDir, int cch);
    void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
    void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszArgs, int cch);
    void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
    void GetHotkey(out short pwHotkey);
    void SetHotkey(short wHotkey);
    void GetShowCmd(out int piShowCmd);
    void SetShowCmd(int iShowCmd);
    void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszIconPath, int cch, out int piIcon);
    void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
    void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
    void Resolve(IntPtr hwnd, uint fFlags);
    void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
}

[ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
internal interface IPropertyStore
{
    void GetCount(out uint cProps);
    void GetAt(uint iProp, out PropertyKey pkey);
    void GetValue(ref PropertyKey key, out PropVariant pv);
    void SetValue(ref PropertyKey key, ref PropVariant pv);
    void Commit();
}
