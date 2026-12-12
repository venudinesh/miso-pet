using dnlib.DotNet;
using dnlib.DotNet.Emit;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

if (args.Length < 2)
{
    Console.Error.WriteLine("usage: inspect|dump|patch <NotchPixel.dll> [arg]");
    return 1;
}

string mode = args[0];
string path = args[1];

if (mode == "patch")
{
    string outPath = args.Length > 2 ? args[2] : path;
    return Patcher.Run(path, outPath);
}

// install / uninstall operate on a folder, not a file. The original DLL is
// kept beside the patched one so uninstall can restore it and so a rebuild of
// the shell never has to be re-downloaded.
if (mode == "install") return Installer.Install(path);
if (mode == "uninstall") return Installer.Uninstall(path);

using var mod = ModuleDefMD.Load(path);

if (mode == "dumpmethod")
{
    string typeFull = args[2];
    string methName = args[3];
    var t = mod.GetTypes().FirstOrDefault(x => x.FullName == typeFull);
    if (t == null) { Console.Error.WriteLine("type not found: " + typeFull); return 1; }
    foreach (var m in t.Methods.Where(m => m.Name == methName))
    {
        Console.WriteLine($"METHOD {m.FullName} handlers={(m.HasBody ? m.Body.ExceptionHandlers.Count : -1)}");
        if (!m.HasBody) continue;
        var body = m.Body;
        Console.WriteLine($"   locals: {body.Variables.Count}");
        for (int i = 0; i < body.Variables.Count; i++)
            Console.WriteLine($"     [{i}] {body.Variables[i].Type.FullName}");
        for (int i = 0; i < body.Instructions.Count; i++)
        {
            var ins = body.Instructions[i];
            Console.WriteLine($"   {i,5} {ins.OpCode.Name,-12} {ins.Operand}");
        }
    }
    return 0;
}

if (mode == "decmap")
{
    string want = args.Length > 2 ? args[2] : "";
    var tmpDir = Path.Combine(Path.GetTempPath(), "miso-dec");
    Directory.CreateDirectory(tmpDir);
    string copyPath = Path.Combine(tmpDir, Path.GetFileName(path));
    File.Copy(path, copyPath, overwrite: true);
    var asm = System.Reflection.Assembly.LoadFrom(copyPath);
    System.Type[] loadedTypes;
    try { loadedTypes = asm.GetTypes(); }
    catch (System.Reflection.ReflectionTypeLoadException e) { loadedTypes = e.Types.Where(t => t != null).ToArray()!; }
    var flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
    System.Reflection.MethodInfo? decrypt = null;
    Console.Error.WriteLine($"loaded types: {loadedTypes.Length}");
    foreach (var t in loadedTypes)
        if (t.FullName != null && (t.FullName.Contains("Private", StringComparison.Ordinal) || t.Name.Contains("58331371", StringComparison.Ordinal)))
            Console.Error.WriteLine($"candidate: {t.FullName}");
    foreach (var guess in new[]
    {
        "<PrivateImplementationDetails>{2E130966-169C-40DA-8C85-5B57A6AFEB2E}+58331371-5B87-4108-A299-12CCA8DC2B2A",
        "<PrivateImplementationDetails>{2E130966-169C-40DA-8C85-5B57A6AFEB2E>.58331371-5B87-4108-A299-12CCA8DC2B2A",
        "<PrivateImplementationDetails>{2E130966-169C-40DA-8C85-5B57A6AFEB2E>",
    })
    {
        var gt = asm.GetType(guess);
        Console.Error.WriteLine($"GetType {guess} -> {(gt == null ? "null" : gt.FullName)}");
        if (gt != null)
        {
            decrypt = gt.GetMethods(flags).FirstOrDefault(m => m.Name == "6" && m.GetParameters().Length == 3);
            if (decrypt != null) break;
        }
    }
    if (decrypt == null)
    foreach (var t in loadedTypes)
    {
        if (!(t.FullName ?? "").Contains("PrivateImplementationDetails", StringComparison.Ordinal)) continue;
        decrypt = t.GetMethods(flags).FirstOrDefault(m => m.Name == "6" && m.GetParameters().Length == 3);
        if (decrypt == null)
            foreach (var n in t.GetNestedTypes())
            {
                decrypt = n.GetMethods(flags).FirstOrDefault(m => m.Name == "6" && m.GetParameters().Length == 3);
                if (decrypt != null) break;
            }
        if (decrypt != null) break;
    }
    if (decrypt == null) { Console.Error.WriteLine("decryptor not found"); return 1; }
    Console.Error.WriteLine($"decryptor: {decrypt.DeclaringType!.FullName}::{decrypt.Name}");

    static bool TryLdc(Instruction ins, out int v)
    {
        v = ins.OpCode.Code switch
        {
            Code.Ldc_I4_0 => 0, Code.Ldc_I4_1 => 1, Code.Ldc_I4_2 => 2, Code.Ldc_I4_3 => 3,
            Code.Ldc_I4_4 => 4, Code.Ldc_I4_5 => 5, Code.Ldc_I4_6 => 6, Code.Ldc_I4_7 => 7,
            Code.Ldc_I4_8 => 8, Code.Ldc_I4_M1 => -1,
            Code.Ldc_I4 or Code.Ldc_I4_S => ins.Operand is int x ? x : int.MinValue,
            _ => int.MinValue,
        };
        return v != int.MinValue;
    }

    int triples = 0, ok = 0, fail = 0;
    foreach (var type in mod.GetTypes())
    foreach (var m in type.Methods)
    {
        if (!m.HasBody || !m.IsIL) continue;
        var insList = m.Body.Instructions;
        for (int i = 0; i < insList.Count; i++)
        {
            var ins = insList[i];
            if (ins.OpCode.Code != Code.Call && ins.OpCode.Code != Code.Callvirt) continue;
            if (ins.Operand is not IMethod im) continue;
            var md = im.ResolveMethodDef();
            if (md == null || md.Name != "6" || !md.FullName.Contains("PrivateImplementationDetails", StringComparison.Ordinal)) continue;
            var vals = new List<int>();
            for (int j = i - 1; j >= 0 && vals.Count < 3; j--)
            {
                if (TryLdc(insList[j], out int v)) vals.Add(v); else break;
            }
            if (vals.Count < 3) continue;
            vals.Reverse();
            triples++;
            try
            {
                var s = decrypt.Invoke(null, new object[] { vals[0], vals[1], vals[2] }) as string;
                ok++;
                if (s != null && s.Contains(want, StringComparison.OrdinalIgnoreCase))
                    Console.WriteLine($"{m.FullName} :: [{vals[0]},{vals[1]},{vals[2]}] :: {s}");
            }
            catch { fail++; }
        }
    }
    Console.Error.WriteLine($"triples={triples} ok={ok} fail={fail}");
    return 0;
}

if (mode == "decfind")
{
    var counts = new Dictionary<MethodDef, int>();
    foreach (var type in mod.GetTypes())
    foreach (var m in type.Methods)
    {
        if (!m.HasBody || !m.IsIL) continue;
        foreach (var ins in m.Body.Instructions)
        {
            if ((ins.OpCode.Code == Code.Call || ins.OpCode.Code == Code.Callvirt) &&
                ins.Operand is IMethod im && im.ResolveMethodDef() is MethodDef md)
                counts[md] = counts.GetValueOrDefault(md) + 1;
        }
    }
    var ranked = counts
        .Where(kv => kv.Key.IsStatic && kv.Key.ReturnType.FullName == "System.String" &&
                     kv.Key.Parameters.Count >= 1 && kv.Key.Parameters.Count <= 3 &&
                     kv.Key.Parameters.All(p => p.Type.FullName == "System.Int32"))
        .OrderByDescending(kv => kv.Value).Take(15);
    foreach (var kv in ranked)
        Console.WriteLine($"{kv.Value,6}  {kv.Key.FullName} params={kv.Key.Parameters.Count}");
    return 0;
}

if (mode == "resmembers")
{
    var t = typeof(EmbeddedResource);
    foreach (var m in t.GetMembers())
        if (m.DeclaringType == t) Console.WriteLine(m.MemberType + " " + m.Name);
    return 0;
}

if (mode == "resdump")
{
    string want = args.Length > 2 ? args[2] : "";
    string outFile = args.Length > 3 ? args[3] : "resdump.bin";
    foreach (var r in mod.Resources)
    {
        if (r is not EmbeddedResource) continue;
        if (!r.Name.ToString().Contains(want, StringComparison.OrdinalIgnoreCase)) continue;
        var er = (EmbeddedResource)r;
        byte[] bytes = er.CreateReader().ReadBytes((int)er.Length);
        File.WriteAllBytes(outFile, bytes);
        Console.WriteLine($"{r.Name} {bytes.Length} -> {outFile}");
    }
    return 0;
}

if (mode == "resources")
{
    foreach (var r in mod.Resources)
    {
        Console.WriteLine($"{r.Name} [{r.ResourceType}] len={(r is EmbeddedResource e ? e.Length : 0)}");
    }
    return 0;
}

if (mode == "strings")
{
    string want = args.Length > 2 ? args[2] : "";
    int scanned = 0;
    foreach (var type in mod.GetTypes())
    foreach (var m in type.Methods)
    {
        if (!m.HasBody || !m.IsIL) continue;
        foreach (var ins in m.Body.Instructions)
        {
            if (ins.OpCode.Code != Code.Ldstr) continue;
            scanned++;
            string s = ins.Operand?.ToString() ?? "";
            if (s.Contains(want, StringComparison.OrdinalIgnoreCase))
                Console.WriteLine($"{m.FullName} :: {s}");
        }
    }
    Console.Error.WriteLine($"ldstr scanned: {scanned}");
    return 0;
}

if (mode == "dump")
{
    string want = args.Length > 2 ? args[2] : "";
    foreach (var type in mod.GetTypes())
    {
        if (!type.FullName.Contains(want, StringComparison.OrdinalIgnoreCase)) continue;
        Console.WriteLine($"TYPE {type.FullName} methods={type.Methods.Count}");
        foreach (var m in type.Methods)
            Console.WriteLine($"   {m.Name}({string.Join(", ", m.Parameters.Select(p => p.Type.FullName))})");
    }
    return 0;
}

if (mode == "inspect")
{
    string typeWant = args.Length > 2 ? args[2] : "ut";
    string sigWant = args.Length > 3 ? args[3] : "SKRect";
    string? outFile = args.Length > 4 ? args[4] : null;

    var type = mod.GetTypes().FirstOrDefault(t => t.Name == typeWant);
    if (type is null) { Console.Error.WriteLine("type not found"); return 1; }

    var sb = new System.Text.StringBuilder();
    foreach (var m in type.Methods)
    {
        var ps = string.Join(", ", m.Parameters.Select(p => p.Type.FullName));
        if (!ps.Contains(sigWant)) continue;
        sb.AppendLine($"METHOD {type.FullName}::{m.Name}({ps})");
        if (!m.HasBody) continue;
        var body = m.Body;
        sb.AppendLine($"   locals: {body.Variables.Count}");
        for (int i = 0; i < body.Variables.Count; i++)
            sb.AppendLine($"     [{i}] {body.Variables[i].Type.FullName}");
        for (int i = 0; i < body.Instructions.Count; i++)
        {
            var ins = body.Instructions[i];
            sb.AppendLine($"   {i,5} {ins.OpCode.Name,-12} {ins.Operand}");
        }
        sb.AppendLine();
    }

    if (outFile is not null) File.WriteAllText(outFile, sb.ToString());
    else Console.Write(sb.ToString());
    return 0;
}

if (mode == "callers")
{
    // callers <name-fragment>
    string frag = args.Length > 2 ? args[2] : "";
    var targets = new List<MethodDef>();
    foreach (var t in mod.GetTypes())
    foreach (var m in t.Methods)
        if (m.Name == frag || m.FullName.Contains(frag, StringComparison.Ordinal))
            targets.Add(m);
    foreach (var t in mod.GetTypes())
    foreach (var m in t.Methods)
    {
        if (!m.HasBody || !m.IsIL) continue;
        foreach (var i in m.Body.Instructions)
        {
            if (i.OpCode.Code is Code.Call or Code.Callvirt && i.Operand is IMethod im &&
                targets.Any(x => x == im.ResolveMethodDef()))
                Console.WriteLine($"CALLER {m.FullName}");
        }
    }
    return 0;
}

Console.Error.WriteLine("unknown mode");
return 1;
internal static class Patcher
{
    /// <summary>
    /// The Miso.Core version to stamp into the shell's assembly reference.
    /// Read from the shipped Miso.Core.dll beside this patcher (or the folder
    /// being patched), never hand-written: a stale stamp (1.0.4 against a
    /// 1.0.5 core) failed every frame pass with FileNotFound, because .NET
    /// does not roll a lower reference up to a higher assembly. Falls back
    /// to this patcher's own version when no core is beside it (standalone
    /// patch runs during development).
    /// </summary>
    private static Version CoreVersion(string inputPath)
    {
        foreach (var dir in new[]
                 {
                     AppContext.BaseDirectory,
                     Path.GetDirectoryName(Path.GetFullPath(inputPath)) ?? "",
                     Path.GetDirectoryName(Path.GetFullPath(
                         Environment.ProcessPath ?? "")) ?? "",
                 })
        {
            if (string.IsNullOrEmpty(dir)) continue;
            var candidate = Path.Combine(dir, "Miso.Core.dll");
            if (!File.Exists(candidate)) continue;

            try
            {
                using var coreMod = ModuleDefMD.Load(candidate);
                if (coreMod.Assembly?.Version is { } v) return v;
            }
            catch
            {
                // Not a readable core assembly; try the next folder.
            }
        }

        var own = typeof(Patcher).Assembly.GetName().Version;
        return own is { } ver ? new Version(ver.Major, ver.Minor, ver.Build, ver.Revision) : new Version(1, 0, 0, 0);
    }

    public static int Run(string input, string output)
    {
        using var mod = ModuleDefMD.Load(input);

        var type = mod.GetTypes().FirstOrDefault(t => t.FullName == "u.ut")
            ?? throw new InvalidOperationException("u.ut not found");

        var method = type.Methods.FirstOrDefault(m =>
            m.Name == "y" &&
            m.Parameters.Count == 6 &&
            m.Parameters[3].Type.FullName == "u.uo" &&
            m.Parameters[4].Type.FullName == "System.Single" &&
            m.Parameters[5].Type.FullName == "System.Boolean" &&
            m.HasBody && m.IsIL)
            ?? throw new InvalidOperationException("tab row renderer not found");

        var body = method.Body;
        var ins = body.Instructions;
        Console.WriteLine("method: " + method.FullName);
        Console.WriteLine($"static={method.IsStatic} hasThis={method.HasThis} params={method.Parameters.Count}");
        foreach (var p in method.Parameters) Console.WriteLine($"   p{p.Index} {p.Type.FullName}");

        int countLocal = -1, afterCount, divider, bltIndex;

        // 1. The panel allow-list array.
        int arrayRef = -1;
        for (int i = 0; i < ins.Count; i++)
        {
            if (ins[i].OpCode == OpCodes.Ldsfld &&
                ins[i].Operand?.ToString()?.Contains("u.uo::lBL", StringComparison.Ordinal) == true)
            {
                arrayRef = i;
                break;
            }
        }
        if (arrayRef < 0) throw new InvalidOperationException("panel array anchor missing");

        // 2. The copy of the enabled panels into the instance array.
        afterCount = -1;
        for (int i = arrayRef; i < ins.Count - 2; i++)
        {
            if (ins[i].OpCode == OpCodes.Ldfld &&
                ins[i].Operand?.ToString()?.Contains("::flf", StringComparison.Ordinal) == true &&
                i + 1 < ins.Count && ins[i + 1].OpCode == OpCodes.Stloc)
            {
                afterCount = i;
                break;
            }
        }
        if (afterCount < 0) throw new InvalidOperationException("panel copy anchor missing");

        for (int i = arrayRef - 1; i >= 0; i--)
        {
            if (ins[i].OpCode == OpCodes.Stloc && ins[i].Operand is Local c &&
                c.Type.FullName == "System.Int32")
            {
                countLocal = c.Index;
                break;
            }
        }
        if (countLocal < 0) throw new InvalidOperationException("count local missing");

        // 3. The divider: first "ldloc <row left>" followed by "ldloc <count>"
        //    after the icon loop.
        divider = -1;
        var cands = new List<int>();
        for (int i = afterCount + 1; i < ins.Count - 1; i++)
        {
            if (ins[i].OpCode == OpCodes.Ldloc && ins[i].Operand is Local l &&
                l.Type.FullName == "System.Single" &&
                ins[i + 1].OpCode == OpCodes.Ldloc &&
                ins[i + 1].Operand is Local l2 && l2.Index == countLocal)
                cands.Add(i);
        }
        for (int i = ins.Count - 1; i >= 0; i--)
        {
            if (cands.Contains(i)) { divider = i; break; }
        }
        if (divider < 0) throw new InvalidOperationException("divider anchor missing");

        var leftLocal = (Local)ins[divider].Operand!;
        var dividerIns = ins[divider];

        // 4. The loop's back edge jumps straight at the divider.
        bltIndex = -1;
        for (int i = divider - 1; i > afterCount; i--)
        {
            if (ins[i].OpCode.Code == Code.Blt || ins[i].OpCode.Code == Code.Blt_S)
            {
                bltIndex = i;
                break;
            }
        }
        if (bltIndex < 0) throw new InvalidOperationException("loop bound anchor missing");

        // 5. The icon draw call gives up the row's vertical centre and icon size.
        int iconCall = -1;
        for (int i = divider; i > afterCount; i--)
        {
            if (ins[i].OpCode == OpCodes.Call &&
                ins[i].Operand?.ToString()?.Contains("SkiaSharp.SKCanvas,NotchPixel.Scene.CardPanel", StringComparison.Ordinal) == true)
            {
                iconCall = i;
                break;
            }
        }
        if (iconCall < 0) throw new InvalidOperationException("icon draw call missing");

        var floats = new List<Local>();
        for (int i = iconCall - 1; i >= afterCount && floats.Count < 3; i--)
            if (ins[i].OpCode == OpCodes.Ldloc && ins[i].Operand is Local f &&
                f.Type.FullName == "System.Single")
                floats.Add(f);

        if (floats.Count < 2) throw new InvalidOperationException("icon geometry locals missing");
        var sizeDef = floats[0];   // pushed last: icon size
        var midYDef = floats[1];   // pushed before it: row centre

        Console.WriteLine($"count[{countLocal}] left[{leftLocal.Index}] size[{sizeDef.Index}] midY[{midYDef.Index}]");

        // --- member refs -----------------------------------------------------
        var canvasType = method.Parameters[1].Type;
        var midXRef = mod.GetMemberRefs().FirstOrDefault(r =>
            r.Name == "get_MidX" && r.DeclaringType != null && r.DeclaringType.Name == "SKRect")
            ?? throw new InvalidOperationException("SKRect.get_MidX not referenced");

        // The stamped version is read from the shipped Miso.Core.dll itself
        // (CoreVersion above), so it can never drift from the core the shell
        // will actually load at paint time.
        var coreVersion = CoreVersion(input);
        var coreAsm = new AssemblyRefUser("Miso.Core", coreVersion);
        Console.WriteLine($"core ref -> Miso.Core, Version={coreVersion}");
        var bridgeType = new TypeRefUser(mod, "Miso", "PetBridge", coreAsm);
        var drawSig = MethodSig.CreateStatic(mod.CorLibTypes.Void,
            canvasType,
            mod.CorLibTypes.Single,   // slot centre X
            mod.CorLibTypes.Single,   // row centre X
            mod.CorLibTypes.Single,   // row centre Y
            mod.CorLibTypes.Single,   // slot pitch
            mod.CorLibTypes.Single,   // icon size
            mod.CorLibTypes.Single);  // alpha
        var drawRef = new MemberRefUser(mod, "DrawCat", drawSig, bridgeType);

        // The row's slot pitch is fyM.n(); the glyph size is fyM.R(). They are
        // different numbers, so the slot offset has to use the pitch.
        IField? fyField = null;
        IMethod? pitchMethod = null;
        foreach (var i in ins)
        {
            if (fyField is null && i.OpCode == OpCodes.Ldfld && i.Operand is IField f &&
                f.FullName == "u.uh u.ut::fyM")
                fyField = f;
            if (pitchMethod is null && i.OpCode == OpCodes.Callvirt && i.Operand is IMethod m &&
                m.FullName.StartsWith("System.Single u.uh::n(", StringComparison.Ordinal))
                pitchMethod = m;
        }
        if (fyField is null || pitchMethod is null)
            throw new InvalidOperationException("row metrics not reachable");

        var countDef = body.Variables[countLocal];

        int copyAt = afterCount - 1;   // the ldarg that starts the panel copy
        int drawAt = divider;          // the divider; the cat goes just before it

        // --- edit 4 (highest offset): divider and gear move one slot right --
        // num12 = left + count*pitch + 10, and everything after the row derives
        // from it. Adding the pitch here keeps the divider between the cat and
        // the gear instead of cutting the cat's ear.
        int num12Local = -1, num12At = -1;
        for (int i = divider + 1; i < Math.Min(ins.Count, divider + 24); i++)
        {
            if ((ins[i].OpCode.Code == Code.Stloc || ins[i].OpCode.Code == Code.Stloc_S) &&
                ins[i].Operand is Local sl && sl.Type.FullName == "System.Single")
            {
                num12Local = sl.Index;
                num12At = i;
                break;
            }
        }
        if (num12Local < 0) throw new InvalidOperationException("divider position local missing");

        int useAt = -1;
        for (int i = num12At + 1; i < ins.Count; i++)
        {
            if ((ins[i].OpCode.Code == Code.Ldloc || ins[i].OpCode.Code == Code.Ldloc_S) &&
                ins[i].Operand is Local ul && ul.Index == num12Local)
            {
                useAt = i;
                break;
            }
        }
        if (useAt < 0) throw new InvalidOperationException("divider use missing");

        var num12Def = body.Variables[num12Local];
        ins.Insert(useAt, Instruction.Create(OpCodes.Ldloc, num12Def));
        ins.Insert(useAt + 1, Instruction.Create(OpCodes.Ldarg_0));
        ins.Insert(useAt + 2, Instruction.Create(OpCodes.Ldfld, fyField!));
        ins.Insert(useAt + 3, Instruction.Create(OpCodes.Callvirt, pitchMethod!));
        ins.Insert(useAt + 4, Instruction.Create(OpCodes.Add));
        ins.Insert(useAt + 5, Instruction.Create(OpCodes.Stloc, num12Def));

        // --- edit 3: paint the cat in that slot ------------------------------
        var draw = new List<Instruction>
        {
            Instruction.Create(OpCodes.Ldarg_1),                  // canvas
            Instruction.Create(OpCodes.Ldloc, leftLocal),
            Instruction.Create(OpCodes.Ldloc, countDef),
            Instruction.Create(OpCodes.Ldc_I4_1),
            Instruction.Create(OpCodes.Sub),
            Instruction.Create(OpCodes.Conv_R4),
            Instruction.Create(OpCodes.Ldarg_0),
            Instruction.Create(OpCodes.Ldfld, fyField!),
            Instruction.Create(OpCodes.Callvirt, pitchMethod!),
            Instruction.Create(OpCodes.Mul),
            Instruction.Create(OpCodes.Add),                      // slot left
            Instruction.Create(OpCodes.Ldarg_0),
            Instruction.Create(OpCodes.Ldfld, fyField!),
            Instruction.Create(OpCodes.Callvirt, pitchMethod!),
            Instruction.Create(OpCodes.Ldc_R4, 0.5f),
            Instruction.Create(OpCodes.Mul),
            Instruction.Create(OpCodes.Add),                      // slot centre
            Instruction.Create(OpCodes.Ldarga, method.Parameters[2]),
            Instruction.Create(OpCodes.Call, midXRef),            // row centre
            Instruction.Create(OpCodes.Ldloc, midYDef),           // row centre Y
            Instruction.Create(OpCodes.Ldarg_0),
            Instruction.Create(OpCodes.Ldfld, fyField!),
            Instruction.Create(OpCodes.Callvirt, pitchMethod!),   // slot pitch
            Instruction.Create(OpCodes.Ldloc, sizeDef),           // icon size
            Instruction.Create(OpCodes.Ldarg, method.Parameters[4]),
            Instruction.Create(OpCodes.Call, drawRef),
        };
        for (int i = 0; i < draw.Count; i++) ins.Insert(drawAt + i, draw[i]);

        // --- edit 2: the icon loop leaves the last slot empty ----------------
        int bltAt = -1;
        for (int i = drawAt - 1; i > afterCount; i--)
        {
            if (ins[i].OpCode.Code == Code.Blt || ins[i].OpCode.Code == Code.Blt_S)
            {
                bltAt = i;
                break;
            }
        }
        if (bltAt < 0) throw new InvalidOperationException("loop bound lost");
        ins.Insert(bltAt, Instruction.Create(OpCodes.Ldc_I4_1));
        ins.Insert(bltAt + 1, Instruction.Create(OpCodes.Sub));

        // --- edit 1: the row counts one more slot ----------------------------
        ins.Insert(copyAt, Instruction.Create(OpCodes.Ldloc, countDef));
        ins.Insert(copyAt + 1, Instruction.Create(OpCodes.Ldc_I4_1));
        ins.Insert(copyAt + 2, Instruction.Create(OpCodes.Add));
        ins.Insert(copyAt + 3, Instruction.Create(OpCodes.Stloc, countDef));

        // --- edit 5: each composite pass starts with the row flag cleared ----
        // The island repaints only on change, so "last row paint was recent" is
        // not a usable liveness test: a still row goes stale. The composite
        // draw runs for both states and calls the row renderer only while the
        // row is open, so clearing at its entry and letting the row renderer
        // set it again in the same pass is the collapse event the hit target
        // needs.
        var hideSig = MethodSig.CreateStatic(mod.CorLibTypes.Void);
        var hideRef = new MemberRefUser(mod, "MarkRowHidden", hideSig, bridgeType);

        var utType = mod.GetTypes().FirstOrDefault(t => t.FullName == "u.ut")
            ?? throw new InvalidOperationException("u.ut missing");
        var composite = utType.Methods.FirstOrDefault(m =>
            m.Name == "l" && m.HasThis && m.HasBody &&
            m.Parameters.Count == 11 &&
            m.Parameters[1].Type.FullName == "SkiaSharp.SKCanvas" &&
            m.Parameters[2].Type.FullName == "System.Single" &&
            m.Parameters[3].Type.FullName == "System.Single" &&
            m.Parameters[4].Type.FullName == "u.uo" &&
            m.Parameters[6].Type.FullName == "SkiaSharp.SKImage" &&
            m.Parameters[8].Type.FullName == "u.uq" &&
            m.Parameters[9].Type.FullName == "System.DateTimeOffset" &&
            m.Parameters[10].Type.FullName == "System.Double")
            ?? throw new InvalidOperationException("island composite renderer missing");

        composite.Body.Instructions.Insert(0, Instruction.Create(OpCodes.Call, hideRef));
        composite.Body.MaxStack = (ushort)Math.Max((int)composite.Body.MaxStack, 1);
        composite.Body.UpdateInstructionOffsets();
        Console.WriteLine($"pass -> {composite.FullName}");

        body.MaxStack = (ushort)Math.Max((int)body.MaxStack, 12);
        body.UpdateInstructionOffsets();

        // --- edit 6: the idle pet face is the pet's own sprite ----------------
        // NotchPixel paints its built-in cat inside the collapsed pill from a
        // 14x10 cell bitmap, in u.ut::y(SKCanvas, float, float, PetKind, lG,
        // float). That is the pet's face in the notch, so it has to be the
        // pet's own art: the body becomes one call into PetBridge and the
        // shell's approximation is never drawn.
        var faceMethod = utType.Methods.FirstOrDefault(m =>
            m.Name == "y" && m.HasBody && m.IsIL &&
            m.Parameters.Count == 7 &&
            m.Parameters[1].Type.FullName == "SkiaSharp.SKCanvas" &&
            m.Parameters[2].Type.FullName == "System.Single" &&
            m.Parameters[3].Type.FullName == "System.Single" &&
            m.Parameters[6].Type.FullName == "System.Single" &&
            m.Parameters[4].Type.FullName.EndsWith("PetKind", StringComparison.Ordinal))
            ?? throw new InvalidOperationException("idle pet face renderer missing");

        // The shell's pet state struct and the species are handed to the bridge
        // boxed, so the pet's art can follow the shell's own action (walk, sit,
        // sleep), frame tick and facing without the patcher naming any of the
        // shell's enum types.
        var stateSig = faceMethod.Parameters[5].Type;
        var kindSig = faceMethod.Parameters[4].Type;
        var stateRef = ((ClassOrValueTypeSig)stateSig).TypeDefOrRef;
        var kindRef = ((ClassOrValueTypeSig)kindSig).TypeDefOrRef;

        var pillSig = MethodSig.CreateStatic(mod.CorLibTypes.Void,
            canvasType,                 // canvas
            mod.CorLibTypes.Single,     // left
            mod.CorLibTypes.Single,     // bottom
            mod.CorLibTypes.Object,     // PetKind (boxed)
            mod.CorLibTypes.Object,     // lG state (boxed)
            mod.CorLibTypes.Single);    // alpha
        var pillRef = new MemberRefUser(mod, "DrawPillFace", pillSig, bridgeType);

        var faceBody = faceMethod.Body;
        faceBody.ExceptionHandlers.Clear();
        faceBody.Instructions.Clear();
        faceBody.Variables.Clear();
        faceBody.InitLocals = false;

        var il = faceBody.Instructions;
        il.Add(Instruction.Create(OpCodes.Ldarg, faceMethod.Parameters[1]));   // canvas
        il.Add(Instruction.Create(OpCodes.Ldarg, faceMethod.Parameters[2]));   // left
        il.Add(Instruction.Create(OpCodes.Ldarg, faceMethod.Parameters[3]));   // bottom
        il.Add(Instruction.Create(OpCodes.Ldarg, faceMethod.Parameters[4]));   // PetKind
        il.Add(Instruction.Create(OpCodes.Box, kindRef));
        il.Add(Instruction.Create(OpCodes.Ldarg, faceMethod.Parameters[5]));   // pet state
        il.Add(Instruction.Create(OpCodes.Box, stateRef));
        il.Add(Instruction.Create(OpCodes.Ldarg, faceMethod.Parameters[6]));   // alpha
        il.Add(Instruction.Create(OpCodes.Call, pillRef));
        il.Add(Instruction.Create(OpCodes.Ret));

        faceBody.MaxStack = 6;
        faceBody.UpdateInstructionOffsets();
        Console.WriteLine($"pill face -> {faceMethod.FullName}");

        // --- edit 7: live traffic on the taskbar ------------------------------
        // a.av::y(SKCanvas, float, float, float, a.aw, f.fB, float, a.aI) is the
        // bar's own paint pass. Its local 1 is the capsule rect, in the same
        // logical units the canvas is scaled into, and it is released back to
        // the parent transform right after the slot loop. Appending one call
        // there puts the readout inside the bar's pass, so it inherits the
        // bar's scale, its position and its auto-hide with no second window.
        var barType = mod.GetTypes().FirstOrDefault(t => t.FullName == "a.av")
            ?? throw new InvalidOperationException("bar painter type missing");

        var barPaint = barType.Methods.FirstOrDefault(m =>
            m.Name == "y" && m.HasThis && m.HasBody && m.IsIL &&
            m.Parameters.Count == 9 &&
            m.Parameters[1].Type.FullName == "SkiaSharp.SKCanvas" &&
            m.Parameters[5].Type.FullName == "a.aw")
            ?? throw new InvalidOperationException("bar paint pass missing");

        var barBody = barPaint.Body;
        int releaseAt = -1;
        for (int i = 0; i < barBody.Instructions.Count; i++)
        {
            var candidate = barBody.Instructions[i];
            if (candidate.OpCode == OpCodes.Callvirt &&
                candidate.Operand is IMethod restore &&
                restore.FullName == "System.Void SkiaSharp.SKCanvas::Restore()")
            {
                releaseAt = i;
                break;
            }
        }
        if (releaseAt < 0) throw new InvalidOperationException("bar release point missing");

        var trafficSig = MethodSig.CreateStatic(mod.CorLibTypes.Void,
            canvasType,                          // canvas
            barBody.Variables[1].Type);          // capsule rect, logical units
        var trafficRef = new MemberRefUser(mod, "DrawTraffic", trafficSig, bridgeType);

        var barRect = barBody.Variables[1];
        if (barRect.Type.FullName != "SkiaSharp.SKRect")
            throw new InvalidOperationException("bar rect local moved");

        // Widen the capsule before the shell paths it. Local 1 is assigned once,
        // early, and everything after that — path, clip, shadow, fill — reads it,
        // so one stretch at the assignment moves the whole pill and leaves an
        // empty bay at its right-hand end for the readout.
        int widenAt = -1;
        for (int i = 0; i < barBody.Instructions.Count; i++)
        {
            var candidate = barBody.Instructions[i];
            if ((candidate.OpCode == OpCodes.Stloc || candidate.OpCode == OpCodes.Stloc_S) &&
                ReferenceEquals(candidate.Operand, barRect))
            {
                widenAt = i;
                break;
            }
        }
        if (widenAt < 0) throw new InvalidOperationException("bar rect assignment missing");

        var widenSig = MethodSig.CreateStatic(mod.CorLibTypes.Void, new ByRefSig(barRect.Type));
        var widenRef = new MemberRefUser(mod, "WidenCapsule", widenSig, bridgeType);

        barBody.Instructions.Insert(widenAt + 1, Instruction.Create(OpCodes.Call, widenRef));
        barBody.Instructions.Insert(widenAt + 1, Instruction.Create(OpCodes.Ldloca, barRect));
        if (releaseAt > widenAt) releaseAt += 2;

        barBody.Instructions.Insert(releaseAt + 1, Instruction.Create(OpCodes.Call, trafficRef));
        barBody.Instructions.Insert(releaseAt + 1, Instruction.Create(OpCodes.Ldloc, barRect));
        barBody.Instructions.Insert(releaseAt + 1, Instruction.Create(OpCodes.Ldarg_1));

        barBody.MaxStack = (ushort)Math.Max((int)barBody.MaxStack, 4);
        barBody.UpdateInstructionOffsets();
        Console.WriteLine($"capsule -> {widenAt} of {barPaint.FullName}");
        Console.WriteLine($"traffic -> {barPaint.FullName}");

        // --- edit 8: the shell's About page carries the Miso name -------------
        // o.ov::y(StackPanel, o.oc) builds the About tab. Its header is
        // Concat(Ky(), Uir): Ky() decrypts to "NotchPixel " and Uir is the
        // shell assembly's version, so both operands become literals here
        // ("Miso " + this build's version). The hyperlink under the header
        // gets the repo path as its text and its handler (o.ov/f::y) gets the
        // repo URL in place of the stub that fetched the upstream site. The
        // Feedback and Partners sections between the page-state init and the
        // Footprint header are skipped with one branch: they only ever
        // pointed at the upstream author's store page, inbox and partners.
        var aboutType = mod.GetTypes().FirstOrDefault(t => t.FullName == "o.ov")
            ?? throw new InvalidOperationException("about builder type missing");
        var about = aboutType.Methods.FirstOrDefault(m =>
            m.Name == "y" && m.HasBody && m.IsIL &&
            m.Parameters.Count == 2 &&
            m.Parameters[0].Type.FullName == "System.Windows.Controls.StackPanel" &&
            m.Parameters[1].Type.FullName == "o.oc")
            ?? throw new InvalidOperationException("about builder missing");
        var aboutBody = about.Body;
        if (aboutBody.ExceptionHandlers.Count != 0)
            throw new InvalidOperationException("about builder has exception handlers; branch skip unsafe");
        var aIns = aboutBody.Instructions;

        static bool CallsStub(Instruction ins, string stubName) =>
            (ins.OpCode.Code is Code.Call or Code.Callvirt) &&
            ins.Operand is IMethod im &&
            im.ResolveMethodDef() is MethodDef md &&
            md.Name == stubName &&
            md.FullName.Contains("PrivateImplementationDetails", StringComparison.Ordinal);

        int concatAt = -1;
        for (int i = 2; i < aIns.Count; i++)
        {
            if (aIns[i].OpCode.Code == Code.Call &&
                aIns[i].Operand?.ToString()?.Contains("System.String::Concat(System.String,System.String)", StringComparison.Ordinal) == true &&
                aIns[i - 1].OpCode.Code == Code.Ldfld &&
                aIns[i - 1].Operand?.ToString()?.Contains("o.ov/Y::Uir", StringComparison.Ordinal) == true &&
                aIns[i - 2].OpCode.Code == Code.Ldloc &&
                CallsStub(aIns[i - 3], "Ky"))
            { concatAt = i; break; }
        }
        if (concatAt < 0) throw new InvalidOperationException("about header concat missing");
        var misoVersion = typeof(Patcher).Assembly.GetName().Version!.ToString(3);
        // Concat(Ky(), Y.Uir) is call/ldloc/ldfld/concat: the middle pair
        // becomes a literal plus a pop, so the stack stays balanced.
        aIns[concatAt - 3].OpCode = OpCodes.Ldstr;
        aIns[concatAt - 3].Operand = "Miso ";
        aIns[concatAt - 2].OpCode = OpCodes.Ldstr;
        aIns[concatAt - 2].Operand = misoVersion;
        aIns[concatAt - 1].OpCode = OpCodes.Nop;
        aIns[concatAt - 1].Operand = null;

        int linkAt = -1;
        for (int i = 0; i < aIns.Count; i++)
        {
            if (CallsStub(aIns[i], "lvI") &&
                aIns[i + 1].Operand?.ToString()?.Contains("Run::.ctor", StringComparison.Ordinal) == true)
            { linkAt = i; break; }
        }
        if (linkAt < 0) throw new InvalidOperationException("about link text missing");
        aIns[linkAt].OpCode = OpCodes.Ldstr;
        aIns[linkAt].Operand = "github.com/venudinesh/miso-pet";

        int initAt = -1, footAt = -1;
        for (int i = 0; i < aIns.Count; i++)
        {
            if (initAt < 0 && (aIns[i].OpCode.Code == Code.Call || aIns[i].OpCode.Code == Code.Callvirt) &&
                aIns[i].Operand?.ToString()?.Contains("o.ov/Y::y()", StringComparison.Ordinal) == true)
                initAt = i;
            if (footAt < 0 && CallsStub(aIns[i], "lvs"))
                footAt = i;
        }
        if (initAt < 0 || footAt < 3) throw new InvalidOperationException($"about section anchors missing (initAt={initAt}, footAt={footAt})");
        aIns.Insert(initAt + 1, Instruction.Create(OpCodes.Br, aIns[footAt - 3]));

        var fType = mod.GetTypes().FirstOrDefault(t => t.FullName == "o.ov/f")
            ?? throw new InvalidOperationException("about handler type missing");
        var handler = fType.Methods.FirstOrDefault(m =>
            m.Name == "y" && m.HasBody && m.IsIL &&
            m.Parameters.Count == 3 &&
            m.Parameters[1].Type.FullName == "System.Object" &&
            m.Parameters[2].Type.FullName == "System.Windows.RoutedEventArgs")
            ?? throw new InvalidOperationException("about link handler missing");
        var hIns = handler.Body.Instructions;
        if (hIns.Count != 3 || !CallsStub(hIns[0], "fQq"))
            throw new InvalidOperationException("about link handler shape changed");
        hIns[0].OpCode = OpCodes.Ldstr;
        hIns[0].Operand = "https://github.com/venudinesh/miso-pet";

        aboutBody.UpdateInstructionOffsets();
        Console.WriteLine($"about -> header=Miso {misoVersion} link=repo feedback+partners skipped");

        // --- edit 9: localization values name Miso, not the shell --------------
        // Every strings.*.json resource is a key->text map (identity for
        // English, translations elsewhere) and the UI shows the values. Values
        // lose the upstream name; keys stay (code looks strings up by key).
        // The literal names the app really uses -- the exe/dll file names, the
        // .notchpixel-backup suffix and the Downloads/Videos folder names --
        // are shielded, so no text lies about the filesystem.
        int renamedValues = 0;
        foreach (var res in mod.Resources.OfType<EmbeddedResource>().ToList())
        {
            string resName = res.Name.ToString();
            if (!resName.Contains(".Localization.strings.", StringComparison.Ordinal) ||
                !resName.EndsWith(".json", StringComparison.Ordinal))
                continue;
            byte[] original = res.CreateReader().ReadBytes((int)res.Length);
            bool bom = original.Length >= 3 && original[0] == 0xEF && original[1] == 0xBB && original[2] == 0xBF;
            string text = Encoding.UTF8.GetString(original, bom ? 3 : 0, original.Length - (bom ? 3 : 0));
            if (JsonNode.Parse(text) is not JsonObject root) continue;
            foreach (var prop in root)
            {
                if (prop.Value is not JsonValue jv || !jv.TryGetValue<string>(out var val)) continue;
                string renamed = val
                    .Replace("NotchPixel.exe", "\u0001", StringComparison.Ordinal)
                    .Replace(".notchpixel-backup", "\u0002", StringComparison.Ordinal)
                    .Replace("Downloads\\NotchPixel", "\u0003", StringComparison.Ordinal)
                    .Replace("Videos\\NotchPixel", "\u0004", StringComparison.Ordinal)
                    .Replace("notchpixel.com", "github.com/venudinesh/miso-pet", StringComparison.Ordinal)
                    .Replace("NotchPixel", "Miso", StringComparison.Ordinal)
                    .Replace("\u0001", "NotchPixel.exe", StringComparison.Ordinal)
                    .Replace("\u0002", ".notchpixel-backup", StringComparison.Ordinal)
                    .Replace("\u0003", "Downloads\\NotchPixel", StringComparison.Ordinal)
                    .Replace("\u0004", "Videos\\NotchPixel", StringComparison.Ordinal);
                if (renamed != val) { root[prop.Key] = JsonValue.Create(renamed); renamedValues++; }
            }
            string outText = root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
            byte[] outBytes = Encoding.UTF8.GetBytes(outText);
            if (bom) outBytes = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(outBytes).ToArray();
            mod.Resources.Remove(res);
            mod.Resources.Add(new EmbeddedResource(resName, outBytes, ManifestResourceAttributes.Public));
        }
        Console.WriteLine($"localization -> renamed {renamedValues} values");

        // --- edit 10: the settings window title is the same concat -----------
        // T.TK::y composes the header as Concat(Ky(), version) for the window
        // chrome, the same pair the About tab used. Same two literals.
        var tkType = mod.GetTypes().FirstOrDefault(t => t.FullName == "T.TK")
            ?? throw new InvalidOperationException("title type missing");
        bool titlePatched = false;
        foreach (var tkMethod in tkType.Methods.Where(m => m.Name == "y" && m.HasBody && m.IsIL))
        {
            var tIns = tkMethod.Body.Instructions;
            for (int i = 0; i + 2 < tIns.Count; i++)
            {
                if (!CallsStub(tIns[i], "Ky")) continue;
                if (tIns[i + 1].OpCode.Code is not (Code.Ldarg or Code.Ldarg_0 or Code.Ldarg_1 or Code.Ldarg_2 or Code.Ldarg_3 or Code.Ldarg_S)) continue;
                if (tIns[i + 2].Operand?.ToString()?.Contains("System.String::Concat(System.String,System.String)", StringComparison.Ordinal) != true) continue;
                tIns[i].OpCode = OpCodes.Ldstr; tIns[i].Operand = "Miso ";
                tIns[i + 1].OpCode = OpCodes.Ldstr; tIns[i + 1].Operand = misoVersion;
                tkMethod.Body.UpdateInstructionOffsets();
                titlePatched = true;
                break;
            }
            if (titlePatched) break;
        }
        if (!titlePatched) throw new InvalidOperationException("settings title concat missing");
        Console.WriteLine($"title -> Miso {misoVersion}");

        // --- edit 11: the settings window title bar is the same pair ----------
        // o.ov::Q(string) builds the window header: the fI() name in bold and
        // r() (the shell version) beside it. Both become literals.
        var header = aboutType.Methods.FirstOrDefault(m =>
            m.Name == "Q" && m.HasBody && m.IsIL &&
            m.ReturnType.FullName == "System.Windows.UIElement" &&
            m.Parameters.Any(p => p.Type.FullName == "System.String"))
            ?? throw new InvalidOperationException("settings header builder missing");
        var qIns = header.Body.Instructions;
        bool namePatched = false, versionPatched = false;
        for (int i = 0; i < qIns.Count; i++)
        {
            if (!namePatched && CallsStub(qIns[i], "fI") &&
                qIns[i + 1].Operand?.ToString()?.Contains("o.ov::fYP", StringComparison.Ordinal) == true)
            {
                qIns[i].OpCode = OpCodes.Ldstr; qIns[i].Operand = "Miso";
                namePatched = true;
            }
            if (!versionPatched && qIns[i].OpCode.Code == Code.Call &&
                qIns[i].Operand?.ToString()?.Contains("o.ov::r()", StringComparison.Ordinal) == true)
            {
                qIns[i].OpCode = OpCodes.Ldstr; qIns[i].Operand = misoVersion;
                versionPatched = true;
            }
        }
        if (!namePatched || !versionPatched) throw new InvalidOperationException("settings header anchors missing");
        header.Body.UpdateInstructionOffsets();
        Console.WriteLine($"window title -> Miso {misoVersion}");

        // --- edit 12: hardcoded display stubs return the Miso text -----------
        // The shell decrypts its strings through PID stubs. The audited map
        // (StubRenames) holds the stubs whose text is a localization key --
        // hardcoded UI sentences that bypass the en.json values from edit 9
        // (settings toggles, tray items, dialogs) -- plus the exact app-name
        // stub, so every remaining caller (window titles, tray tooltip)
        // reads Miso too. Literal file/folder names inside the texts are
        // shielded unchanged. A stub missing in a future shell is skipped.
        var pidType = mod.GetTypes().FirstOrDefault(t =>
                t.FullName != null &&
                t.FullName.Contains("PrivateImplementationDetails", StringComparison.Ordinal) &&
                t.Methods.Any(m => m.Name == "6" && m.IsStatic && m.ReturnType.FullName == "System.String"))
            ?? throw new InvalidOperationException("string stub type missing");
        int stubsPatched = 0, stubsMissing = 0;
        foreach (var (stubName, renamed) in Miso.ShellPatch.StubRenames.Map)
        {
            var stub = pidType.Methods.FirstOrDefault(m => m.Name == stubName && m.HasBody);
            if (stub == null) { stubsMissing++; continue; }
            var stubBody = stub.Body;
            stubBody.ExceptionHandlers.Clear();
            stubBody.Instructions.Clear();
            stubBody.Variables.Clear();
            stubBody.InitLocals = false;
            stubBody.Instructions.Add(Instruction.Create(OpCodes.Ldstr, renamed));
            stubBody.Instructions.Add(Instruction.Create(OpCodes.Ret));
            stubBody.MaxStack = 1;
            stubBody.UpdateInstructionOffsets();
            stubsPatched++;
        }
        if (stubsPatched == 0) throw new InvalidOperationException("no string stubs patched");
        Console.WriteLine($"stubs -> renamed {stubsPatched} (missing {stubsMissing})");

        mod.Write(output);
        Console.WriteLine("patched -> " + output);
        return 0;
    }
}

internal static class Installer
{
    private const string Shell = "NotchPixel.dll";
    private const string Original = "NotchPixel.dll.orig";

    /// <summary>
    /// Patch the shell in place, keeping the untouched copy beside it. Running
    /// this twice patches the original again rather than a patched file, so the
    /// three insertions never stack.
    /// </summary>
    public static int Install(string folder)
    {
        string dll = Path.Combine(folder, Shell);
        string original = Path.Combine(folder, Original);

        if (!File.Exists(dll))
        {
            Console.Error.WriteLine($"not found: {dll}");
            return 1;
        }

        if (!File.Exists(original))
        {
            File.Copy(dll, original);
            Console.WriteLine($"backup -> {Original}");
        }

        string temp = Path.Combine(Path.GetTempPath(), "NotchPixel.dll.petpatch");
        int rc = Patcher.Run(original, temp);
        if (rc != 0 || !File.Exists(temp)) return rc;

        File.Copy(temp, dll, overwrite: true);
        File.Delete(temp);
        Console.WriteLine($"patched -> {dll}");
        return 0;
    }

    public static int Uninstall(string folder)
    {
        string dll = Path.Combine(folder, Shell);
        string original = Path.Combine(folder, Original);

        if (!File.Exists(original))
        {
            Console.WriteLine("no backup: the shell was never patched");
            return 0;
        }

        File.Copy(original, dll, overwrite: true);
        File.Delete(original);
        Console.WriteLine($"restored -> {dll}");

        // The patched deps.json (Miso.Core/Miso.Hook in the shell's graph)
        // goes back to the shell's own file: leaving the pet's entries in
        // an unpatched shell's manifest is harmless but untidy, and the
        // .bak is the only copy of the original graph.
        string deps = Path.Combine(folder, "NotchPixel.deps.json");
        string depsBak = deps + ".bak";
        if (File.Exists(depsBak))
        {
            File.Copy(depsBak, deps, overwrite: true);
            Console.WriteLine($"restored -> {deps}");
        }

        return 0;
    }
}
