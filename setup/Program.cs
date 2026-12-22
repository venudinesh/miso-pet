using System.Diagnostics;

namespace Miso.Setup;

internal sealed class Options
{
    public bool Silent { get; set; }
    public string? Source { get; set; }

    /// <summary>How the source folder was found; goes straight into the log.</summary>
    public string SourceOrigin { get; set; } = "given on the command line";

    public string? Destination { get; set; }
    public bool Desktop { get; set; } = true;
    public bool StartMenu { get; set; } = true;
    public bool Startup { get; set; }
    public bool Launch { get; set; } = true;
    public bool Force { get; set; }
}

internal static class Program
{
    [STAThread]
    private static int Main(string[] rawArgs)
    {
        var options = Parse(rawArgs);
        if (options is null) return 2;

        ApplicationConfiguration.Initialize();

        if (options.Silent) return Silent(options);

        Application.Run(new WizardForm(options));
        return 0;
    }

    private static Options? Parse(string[] args)
    {
        var o = new Options();

        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i].ToLowerInvariant();

            bool Value(out string v)
            {
                v = i + 1 < args.Length ? args[i + 1] : "";
                return v.Length > 0;
            }

            switch (a)
            {
                case "/s" or "-s" or "--silent":
                    o.Silent = true;
                    break;
                case "/source" or "--source":
                    if (Value(out var src)) { o.Source = src; i++; }
                    break;
                case "/dest" or "/dir" or "--dest":
                    if (Value(out var dst)) { o.Destination = dst; i++; }
                    break;
                case "/launch":
                    o.Launch = true;
                    break;
                case "/nolaunch":
                    o.Launch = false;
                    break;
                case "/nodekstop" or "/nodesktop":
                    o.Desktop = false;
                    break;
                case "/nostartmenu":
                    o.StartMenu = false;
                    break;
                case "/startup":
                    o.Startup = true;
                    break;
                case "/force":
                    o.Force = true;
                    break;
                case "/?" or "/help" or "-h" or "--help":
                    Console.WriteLine(Help);
                    return null;
                default:
                    // A bare first argument is taken as the source folder.
                    if (!a.StartsWith('/') && !a.StartsWith('-') && o.Source is null)
                        o.Source = args[i];
                    break;
            }
        }

        return o;
    }

    private const string Help = """
        Miso Setup

          MisoSetup.exe                       interactive wizard
          MisoSetup.exe <sourceFolder>        wizard, pre-filled source

          /S                    run with no UI
          /source <folder>      app files to patch
          /dest <folder>        install folder (default: %LOCALAPPDATA%\Programs\Miso)
          /nodesktop            skip the desktop shortcut
          /nostartmenu          skip the Start menu shortcut
          /startup              add a shortcut to the Startup folder
          /nolaunch             do not start the app afterwards
          /force                replace an existing install without asking

        Exit codes: 0 ok, 1 failed, 2 bad arguments.
        """;

    /// <summary>Headless run. Everything goes to the log file; exit code is the result.</summary>
    private static int Silent(Options o)
    {
        string logPath = Path.Combine(Path.GetTempPath(), "MisoSetup.log");
        using var log = new StreamWriter(logPath, append: false) { AutoFlush = true };

        void Say(string line)
        {
            log.WriteLine(line);
            Console.WriteLine(line);
        }

        try
        {
            Say($"Miso Setup (silent) {DateTime.Now:u}");
            var runner = new Installer(o, Say, _ => { });
            var result = runner.Run();
            Say(result.Message);
            return result.Ok ? 0 : 1;
        }
        catch (Exception ex)
        {
            Say("failed: " + ex.Message);
            return 1;
        }
    }
}

/// <summary>Result of one install run.</summary>
internal sealed record InstallResult(bool Ok, string Message, string? InstallDir = null, string? Version = null);
