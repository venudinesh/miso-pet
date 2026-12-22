using Miso.Patch;

// Miso licence/integrity neutraliser - command line front end.
//
// The engine lives in ../shared/Patcher.cs so the setup wizard and this CLI
// cannot drift apart. See ANALYSIS.md for why each method is on the list.
//
//   Miso.Patch.exe [sourceDir] [destDir]
//
// Defaults: the unpackaged app copy and Miso_patched, both beside the repo root.

string appDir = args.Length > 0
    ? Path.GetFullPath(args[0])
    : @"D:\Projects\Miso\Miso_app";

string outDir = args.Length > 1
    ? Path.GetFullPath(args[1])
    : @"D:\Projects\Miso\Miso_patched";

var payload = Patcher.Inspect(appDir);
if (!payload.Usable)
{
    Console.Error.WriteLine($"source rejected: {payload.Problem}");
    Console.Error.WriteLine($"  {appDir}");
    return 2;
}

Console.WriteLine($"source  {appDir}");
Console.WriteLine($"        {payload.FileCount} files, {Patcher.FormatSize(payload.Bytes)}, version {payload.Version}");
Console.WriteLine($"target  {outDir}");

// A previous run leaves the runtime DLLs mapped if the app is still open.
try
{
    Patcher.Clear(outDir);
}
catch (Exception ex)
{
    Console.Error.WriteLine();
    Console.Error.WriteLine("cannot clear the old target: " + ex.Message);
    Console.Error.WriteLine("close Miso and try again - it holds clrjit.dll open.");
    return 3;
}

var report = Patcher.Apply(appDir, outDir, Console.WriteLine);

Console.WriteLine();
if (report.Succeeded)
{
    Console.WriteLine($"clean. {report.Applied}/{Patcher.ExpectedPatchCount} patches, tree at {outDir}");
    return 0;
}

Console.Error.WriteLine(report.Error ?? "patch run failed");
return 1;
