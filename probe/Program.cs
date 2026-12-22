using System.Reflection;

if (args.Length < 1) { Console.Error.WriteLine("usage: probe <assembly>"); return 2; }
var asm = Assembly.LoadFrom(Path.GetFullPath(args[0]));
var t = asm.GetType("u.uk");
if (t is null) { Console.Error.WriteLine("u.uk not found"); return 3; }
var m = t.GetMethod("y", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(int) }, null);
var flag = t.GetMethod("y", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
var code = t.GetMethod("l", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
Console.WriteLine($"guard flag: {(flag is null ? "?" : flag.Invoke(null, null))}");
for (int i = 0; i < 4; i++)
{
    try { Console.WriteLine($"uk.y({i}) = {m!.Invoke(null, new object[] { i })}"); }
    catch (Exception ex) { Console.WriteLine($"uk.y({i}) threw {ex.GetType().Name}: {ex.Message}"); }
}
Console.WriteLine($"guard failure code: {(code is null ? "?" : code.Invoke(null, null))}");
return 0;
