using System.Text.Json;
using System.Text.Json.Nodes;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace Miso.Patch;

/// <summary>
/// The whole bypass, in one place. Both the CLI (patch/) and the setup wizard
/// (setup/) call into this, so there is exactly one spec table and one IL
/// rewriter in the tree.
/// </summary>
public static class Patcher
{
    /// <summary>Total methods rewritten when everything applies.</summary>
    public static int ExpectedPatchCount => Specs.Length;

    // Every method we neutralise. Type, method, exact parameter list.
    private static readonly PatchSpec[] Specs =
    [
        // --- O.OW: the verdict machine -> always "full" -----------------------
        new("Miso.Core", "O.OW", "y", [ "O.Ok", "System.DateTimeOffset" ],                    PatchKind.FullVerdict),
        new("Miso.Core", "O.OW", "y", [ "O.Ok", "System.DateTimeOffset", "System.Boolean" ],  PatchKind.FullVerdict),
        new("Miso.Core", "O.OW", "y", [ "System.Boolean", "System.Boolean", "System.Boolean" ], PatchKind.FullVerdict),
        new("Miso.Core", "O.OW", "y", [ "O.Op" ],                                             PatchKind.Identity),

        // --- O.Op: the verdict struct itself -> never trial, never expired ----
        // The card in ov.cs reads Op directly off a captured delegate, so the
        // producers above are not the only path into the UI. Neutralising the
        // predicates means every consumer, cached or not, sees a full licence.
        new("Miso.Core", "O.Op", "O", [ ], PatchKind.False),   // is trial
        new("Miso.Core", "O.Op", "U", [ ], PatchKind.False),   // is expired
        new("Miso.Core", "O.Op", "z", [ ], PatchKind.False),   // is blocked
        new("Miso.Core", "O.Op", "m", [ ], PatchKind.False),   // unusable

        // --- Q.QC: the published licence snapshot ------------------------------
        new("Miso", "Q.QC", "l", [ ], PatchKind.FullVerdict),

        // --- o.of: unpackaged detector -----------------------------------------
        new("Miso", "o.of", "y", [ ], PatchKind.False),

        // --- o.ol: identity, manifest hash, signature chain --------------------
        new("Miso", "o.ol", "y", [ ], PatchKind.False),
        new("Miso", "o.ol", "l", [ ], PatchKind.False),
        new("Miso", "o.ol", "f", [ ], PatchKind.False),
        new("Miso", "o.ol", "O", [ ], PatchKind.False),

        // U() arms the two integrity timers: G() at 40-100 s hashes the manifest
        // and asset files, m() at 120-540 s walks the CMS signature chain. The
        // getters above are pinned false so the flags never reach the verdict,
        // but m() still runs - and it is the only place that pulls in
        // System.Security.Cryptography.Pkcs, which throws FileNotFoundException
        // on a timer thread and takes the process down with it. A no-op U()
        // means neither timer is ever created.
        new("Miso", "o.ol", "U", [ ], PatchKind.Void),

        // --- u.uk: the native layout-scale guard -------------------------------
        // y() is the "the guard failed" flag; y(int) hands out the decrypted
        // scale array. With the guard dead, U() throws CryptographicException,
        // l(3) sets the flag and returns { 0.29, 0.37, 0.41, 0.5 } - which is a
        // nag, not a layout. Both call sites (uO.y(UM), uO.f(CardPanel)) are
        // identity at 1.0, so returning 1.0f puts every metric back on uh/lBp.
        new("Miso", "u.uk", "y", [ ],                 PatchKind.False),
        new("Miso", "u.uk", "y", [ "System.Int32" ],  PatchKind.One),

        // --- G.Gn: the two gate aggregates --------------------------------------
        new("Miso", "G.Gn", "get_UVu", [ ], PatchKind.False),
        new("Miso", "G.Gn", "get_UVh", [ ], PatchKind.False),

        // --- u.uo: the island render state --------------------------------------
        // S() => lje, seeded from ljJ = !hb.U()   (hb.U() == "is packaged").
        // True is the trial island: Shelf + Clipboard only, no panel picker.
        // False is a fully licensed, packaged install: every panel, Expanded on
        // hover. Z() => S() ? !N() : false, redundant but pinned so a later
        // k(true) setter cannot flip the Hud overlay back to the card.
        new("Miso", "u.uo", "S", [ ], PatchKind.False),
        new("Miso", "u.uo", "Z", [ ], PatchKind.False),

        // --- Q.Qu: notification mirroring ---------------------------------------
        // z() is the listener start-up: it reads h.hb.U() ("this process has
        // package identity") and bails with a log line when it is false. That
        // gate is the only thing standing between the app and
        // UserNotificationListener - the API itself works fine from an
        // unpackaged process on this build, and RequestAccessAsync returns
        // Allowed. Flipping just this one call site leaves the other fourteen
        // consumers of h.hb.U() (theme, taskbar, shell integration) on the
        // unpackaged path they were already using.
        new("Miso", "Q.Qu/z", "MoveNext", [ ], PatchKind.CallTrue, "h.hb::U"),

        // --- traffic monitor: settings-owned rendering and sampling hooks ---
        // Every call below lands in Miso.Traffic.dll, staged beside the app.
        // zS.y formats every byte/bit rate in the stats widget and overlay.
        new("Miso.Core", "z.zS", "y", [ "System.Double", "System.Boolean" ],
            PatchKind.ReplaceBodyHook, "FormatSpeed"),
        // zZ.y narrows the interface list before the sampler diffs it. The hook
        // keeps the original filter and adds the selected-adapter LUID.
        new("Miso.Core", "z.zZ", "y", [ "System.Collections.Generic.IReadOnlyList`1<z.zN>" ],
            PatchKind.ReplaceBodyHook, "FilterAdapters"),
        // Qc.y(double) is the sampler gate; its argument is the interval in seconds.
        new("Miso", "Q.Qc", "y", [ "System.Double" ],
            PatchKind.IntervalOverride, "EffectiveInterval"),
        // uT.E builds the stats rows and the ↓/↑ network line.
        new("Miso", "u.ut", "E", [ "SkiaSharp.SKCanvas", "SkiaSharp.SKRect", "System.Single", "u.uq" ],
            PatchKind.AfterStringConcat, "HidePillNetwork"),
        new("Miso", "u.ut", "E", [ "SkiaSharp.SKCanvas", "SkiaSharp.SKRect", "System.Single", "u.uq" ],
            PatchKind.StatsRowTransform, "TransformStatsRow"),
        // Overlay render loop: builder tuple post-process, and item order swap.
        new("Miso", "u.ut", "y",
            [ "SkiaSharp.SKCanvas", "SkiaSharp.SKRect", "u.uo", "u.uq", "System.DateTimeOffset", "System.Single" ],
            PatchKind.OverlayTuplePost, "PostOverlayItem"),
        new("Miso", "u.ut", "y",
            [ "SkiaSharp.SKCanvas", "SkiaSharp.SKRect", "u.uo", "u.uq", "System.DateTimeOffset", "System.Single" ],
            PatchKind.OverlayOrder, "OrderOverlayItems"),
        // ov.O builds the settings pages; attach adds the Traffic monitor page
        // after the built-in name array is assigned and before the sort runs.
        new("Miso", "o.ov", "O",
            [ "a.aO", "o.oc", "System.Action`1<System.Func`2<a.aO,a.aO>>" ],
            PatchKind.AttachSettings, "AttachSettings"),
        // Taskbar traffic readout: slot Extra index 2, drawn before the switch
        // in av.f (horizontal docks) and av.y (side docks).
        new("Miso", "a.av", "l", [ "a.aw" ], PatchKind.AddTaskbarSlot, "TaskbarSlotWidth"),
        new("Miso", "a.av", "f",
            [ "SkiaSharp.SKCanvas", "f.fc", "SkiaSharp.SKRect", "a.aw", "System.Single" ],
            PatchKind.TaskbarDraw, "DrawTaskbar"),
        new("Miso", "a.av", "y",
            [ "SkiaSharp.SKCanvas", "f.fc", "SkiaSharp.SKRect", "a.aw", "System.Single" ],
            PatchKind.TaskbarDrawVertical, "DrawTaskbar"),
        new("Miso", "G.Gn", "y", [ "a.aY" ], PatchKind.TaskbarClickGuard, "TaskbarClickGuard"),
        new("Miso", "G.Gn", "y", [ "f.fc", "a.aw" ], PatchKind.TaskbarTooltipGuard, "TaskbarClickGuard"),
        // Cat palette per '#' pixel in the shared pixel-pet renderer; dog and
        // bunny fall through with the foreground colour untouched.
        new("Miso", "u.ut", "y",
            [ "SkiaSharp.SKCanvas", "System.Single", "System.Single", "Miso.Core.Widgets.PetKind", "l.lG", "System.Single" ],
            PatchKind.PetPixelColor, "PetPixelColor"),
        // The compact pill rewrote Walk to Sit before drawing, freezing the
        // walk cycle; drop that branch so the cat keeps its current action.
        new("Miso", "u.ut", "l",
            [ "SkiaSharp.SKCanvas", "SkiaSharp.SKRect", "u.ux", "System.Single" ],
            PatchKind.PetActionPassThrough, "PetActionPassThrough"),
        // Fresh profiles have no %APPDATA%\NotchPixel\settings.json, so the
        // resting island takes its idle-face default from aO's parameterless
        // constructor. Miso bakes in "empty" (nothing on the island) even though
        // the pet kind already defaults to "cat"; route that one seed through
        // the helper to make it "pet", so a first run shows the cat. A saved
        // settings.json never passes through here, so an explicit choice wins.
        new("Miso", "a.aO", ".ctor", [ ], PatchKind.DefaultIdleFace, "DefaultIdleFace"),
    ];

    /// <summary>Assemblies the spec table touches.</summary>
    public static IReadOnlyList<string> RequiredAssemblies { get; } =
        Specs.Select(s => s.Assembly).Distinct().Select(a => a + ".dll").ToArray();

    /// <summary>
    /// Looks at a folder and says whether it is a Miso payload we can patch.
    /// </summary>
    public static PayloadInfo Inspect(string dir)
    {
        var info = new PayloadInfo { Directory = dir };

        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
        {
            info.Problem = "folder not found";
            return info;
        }

        string exe = Path.Combine(dir, "Miso.exe");
        if (!File.Exists(exe))
        {
            info.Problem = "Miso.exe is not in there";
            return info;
        }

        foreach (string asm in RequiredAssemblies)
        {
            if (!File.Exists(Path.Combine(dir, asm)))
            {
                info.Problem = $"{asm} is missing";
                return info;
            }
        }

        info.ExePath = exe;
        info.Version = FileVersionInfoSafe(exe);

        try
        {
            var files = new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories);
            foreach (var f in files)
            {
                info.FileCount++;
                info.Bytes += f.Length;
            }
        }
        catch (Exception ex)
        {
            info.Problem = "cannot read the folder: " + ex.Message;
            return info;
        }

        info.Usable = true;
        return info;
    }

    /// <summary>
    /// Copies <paramref name="sourceDir"/> to <paramref name="destDir"/> and
    /// rewrites every assembly in the spec table inside the copy. The source is
    /// never touched.
    /// </summary>
    public static PatchReport Apply(string sourceDir, string destDir, Action<string>? log = null)
    {
        var report = new PatchReport();

        void Say(string line)
        {
            report.Log.Add(line);
            log?.Invoke(line);
        }

        if (PathsEqual(sourceDir, destDir))
        {
            report.Error = "source and destination are the same folder";
            return report;
        }

        var payload = Inspect(sourceDir);
        if (!payload.Usable)
        {
            report.Error = payload.Problem ?? "source is not a Miso payload";
            return report;
        }

        try
        {
            Say($"copying {payload.FileCount} files ({FormatSize(payload.Bytes)})");
            CopyTree(sourceDir, destDir, Say);
            StageTrafficHelper(destDir, Say);
            PatchDepsJson(destDir, Say);
        }
        catch (Exception ex)
        {
            report.Error = "copy failed: " + ex.Message;
            return report;
        }

        foreach (var group in Specs.GroupBy(s => s.Assembly))
        {
            string path = Path.Combine(destDir, group.Key + ".dll");
            Say($"patching {group.Key}.dll");
            var (applied, failed, lines) = PatchAssembly(path, group.ToArray());
            foreach (var line in lines) Say(line);
            report.Applied += applied;
            report.Failed += failed;
        }

        report.Succeeded = report.Failed == 0 && report.Applied == Specs.Length;
        if (!report.Succeeded)
            report.Error = $"{report.Failed} patch(es) did not apply";

        return report;
    }

    /// <summary>Removes a previous install tree, tolerating read-only leftovers.</summary>
    public static void Clear(string dir)
    {
        if (!Directory.Exists(dir)) return;

        foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
        {
            try
            {
                var attrs = File.GetAttributes(file);
                if (attrs.HasFlag(FileAttributes.ReadOnly))
                    File.SetAttributes(file, attrs & ~FileAttributes.ReadOnly);
            }
            catch { /* best effort; the delete below reports the real problem */ }
        }

        Directory.Delete(dir, recursive: true);
    }

    // ------------------------------------------------------------------ internals

    private static (int Applied, int Failed, List<string> Lines) PatchAssembly(string path, PatchSpec[] specs)
    {
        var lines = new List<string>();
        int applied = 0, failed = 0;

        var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(Path.GetDirectoryName(path)!);

        // Read through a MemoryStream: Cecil keeps the source stream open for the
        // life of the module, and we need the file closed before we overwrite it.
        byte[] source = File.ReadAllBytes(path);
        using var input = new MemoryStream(source, writable: false);
        using var module = ModuleDefinition.ReadModule(input, new ReaderParameters
        {
            AssemblyResolver = resolver,
            ReadWrite = false,
            ReadingMode = ReadingMode.Immediate,
        });

        foreach (var spec in specs)
        {
            var type = module.GetType(spec.TypeFullName);
            if (type is null)
            {
                lines.Add($"  MISS  type {spec.TypeFullName}");
                failed++;
                continue;
            }

            var method = FindMethod(type, spec);
            if (method is null)
            {
                lines.Add($"  MISS  {spec.TypeFullName}::{spec.Method}({string.Join(", ", spec.Parameters)})");
                failed++;
                continue;
            }

            if (spec.Kind == PatchKind.CallTrue)
            {
                if (!ForceCallTrue(method, spec.CallTarget ?? ""))
                {
                    lines.Add($"  MISS  {spec.TypeFullName}::{spec.Method} has no call to {spec.CallTarget}");
                    failed++;
                    continue;
                }
            }
            else if (IsHookKind(spec.Kind))
            {
                try
                {
                    ApplyHook(module, method, spec);
                }
                catch (Exception ex)
                {
                    lines.Add($"  MISS  {spec.TypeFullName}::{spec.Method} hook {spec.CallTarget}: {ex.Message}");
                    failed++;
                    continue;
                }
            }
            else
            {
                Rewrite(method, spec.Kind);
            }

            lines.Add($"  ok    {spec.TypeFullName}::{spec.Method}({string.Join(", ", spec.Parameters)}) -> {spec.Kind}");
            applied++;
        }
        // Sanity pass: read the rewritten bodies back out of the metadata.
        foreach (var spec in specs)
        {
            var type = module.GetType(spec.TypeFullName);
            var method = type is null ? null : FindMethod(type, spec);
            if (method is null) continue;
            var text = string.Join("; ", method.Body.Instructions.Select(i => i.OpCode.Name));
            lines.Add($"        {spec.Method} :: {text}");
        }

        using (var output = new MemoryStream())
        {
            // The packer clears the ILONLY corflag to defeat Cecil-based tooling.
            // Both assemblies are pure IL (they run on the CoreCLR), so the flag is
            // restored before writing.
            module.Attributes |= ModuleAttributes.ILOnly;

            module.Write(output, new WriterParameters { WriteSymbols = false });
            output.Position = 0;
            using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
            output.CopyTo(fs);
        }

        lines.Add($"  written ({applied} applied, {failed} failed)");
        return (applied, failed, lines);
    }

    private static MethodDefinition? FindMethod(TypeDefinition type, PatchSpec spec)
    {
        // Obfuscated members are either plain methods or [SpecialName] property
        // getters. Try the literal name first, then the property accessor.
        var byName = type.Methods
            .Where(m => m.Name == spec.Method && m.Parameters.Count == spec.Parameters.Length)
            .Where(m => SignatureMatches(m, spec.Parameters))
            .ToList();

        if (byName.Count >= 1) return byName[0];

        string prop = spec.Method.StartsWith("get_", StringComparison.Ordinal)
            ? spec.Method[4..]
            : spec.Method;

        var property = type.Properties.FirstOrDefault(p => p.Name == prop && p.GetMethod is not null);
        return property?.GetMethod;
    }

    private static bool SignatureMatches(MethodDefinition m, string[] expected)
    {
        for (int i = 0; i < expected.Length; i++)
        {
            if (!string.Equals(m.Parameters[i].ParameterType.FullName, expected[i], StringComparison.Ordinal))
                return false;
        }
        return true;
    }

    private static void Rewrite(MethodDefinition method, PatchKind kind)
    {
        method.Body ??= new MethodBody(method);
        var body = method.Body;
        body.Instructions.Clear();
        body.ExceptionHandlers.Clear();
        body.Variables.Clear();
        body.InitLocals = false;

        var il = body.GetILProcessor();

        switch (kind)
        {
            case PatchKind.False:
                il.Emit(OpCodes.Ldc_I4_0);
                il.Emit(OpCodes.Ret);
                break;

            case PatchKind.One:
                // return 1.0f;  (int-parameter methods simply ignore the arg)
                il.Emit(OpCodes.Ldc_R4, 1f);
                il.Emit(OpCodes.Ret);
                break;

            case PatchKind.Identity:
                // y(Op) -> return the argument untouched.
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ret);
                break;

            case PatchKind.FullVerdict:
                // return Op.Qa;  (the "full" singleton, wherever Op lives)
                // Resolved through the return type: the method may live in the
                // main assembly while Op lives in Miso.Core.
                var returnType = method.ReturnType.Resolve()
                    ?? throw new InvalidOperationException($"{method.ReturnType.FullName} did not resolve");
                var qa = returnType.Fields.FirstOrDefault(f => f.Name == "Qa")
                    ?? throw new InvalidOperationException($"{returnType.FullName}::Qa not found");
                il.Emit(OpCodes.Ldsfld, method.Module.ImportReference(qa));
                il.Emit(OpCodes.Ret);
                break;

            case PatchKind.Void:
                // An empty body. Valid for any method that returns void; for a
                // value-returning one it would need a default pushed first, so
                // refuse rather than emit a method that fails verification.
                if (method.ReturnType.MetadataType != MetadataType.Void)
                    throw new InvalidOperationException(
                        $"{method.FullName} returns {method.ReturnType.FullName}; Void needs a void method");
                il.Emit(OpCodes.Ret);
                break;
        }
    }

    private static bool IsHookKind(PatchKind kind) => kind is
        PatchKind.ReplaceBodyHook or
        PatchKind.IntervalOverride or
        PatchKind.AfterStringConcat or
        PatchKind.StatsRowTransform or
        PatchKind.OverlayTuplePost or
        PatchKind.OverlayOrder or
        PatchKind.AttachSettings or
        PatchKind.AddTaskbarSlot or
        PatchKind.TaskbarDraw or
        PatchKind.TaskbarDrawVertical or
        PatchKind.TaskbarClickGuard or
        PatchKind.TaskbarTooltipGuard or
        PatchKind.PetPixelColor or
        PatchKind.PetActionPassThrough or
        PatchKind.DefaultIdleFace;

    private static void ApplyHook(ModuleDefinition module, MethodDefinition method, PatchSpec spec)
    {
        string hookName = spec.CallTarget ?? throw new InvalidOperationException("hook target missing");
        switch (spec.Kind)
        {
            case PatchKind.ReplaceBodyHook:
                ReplaceBodyHook(module, method, hookName);
                break;
            case PatchKind.IntervalOverride:
                IntervalOverride(module, method, hookName);
                break;
            case PatchKind.AfterStringConcat:
                AfterStringConcat(module, method, hookName);
                break;
            case PatchKind.StatsRowTransform:
                StatsRowTransform(module, method, hookName);
                break;
            case PatchKind.OverlayTuplePost:
                OverlayTuplePost(module, method, hookName);
                break;
            case PatchKind.OverlayOrder:
                OverlayOrder(module, method, hookName);
                break;
            case PatchKind.AttachSettings:
                AttachSettings(module, method, hookName);
                break;
            case PatchKind.AddTaskbarSlot:
                AddTaskbarSlot(module, method, hookName);
                break;
            case PatchKind.TaskbarDraw:
                TaskbarDraw(module, method, hookName, returnsBool: false);
                break;
            case PatchKind.TaskbarDrawVertical:
                TaskbarDraw(module, method, hookName, returnsBool: true);
                break;
            case PatchKind.TaskbarClickGuard:
                TaskbarClickGuard(module, method, hookName);
                break;
            case PatchKind.TaskbarTooltipGuard:
                TaskbarTooltipGuard(module, method, hookName);
                break;
            case PatchKind.PetPixelColor:
                PetPixelColor(module, method, hookName);
                break;
            case PatchKind.PetActionPassThrough:
                PetActionPassThrough(method);
                break;
            case PatchKind.DefaultIdleFace:
                DefaultIdleFaceHook(module, method, hookName);
                break;
            default:
                throw new InvalidOperationException($"not a hook kind: {spec.Kind}");
        }
    }

    private static AssemblyNameReference EnsureTrafficReference(ModuleDefinition module)
    {
        foreach (var reference in module.AssemblyReferences)
            if (reference.Name == "Miso.Traffic")
                return reference;

        var traffic = new AssemblyNameReference("Miso.Traffic", new Version(1, 0, 0, 0));
        module.AssemblyReferences.Add(traffic);
        return traffic;
    }

    private static MethodReference HookMethod(
        ModuleDefinition module,
        string name,
        TypeReference returnType,
        params TypeReference[] parameterTypes)
    {
        var hookType = new TypeReference("Miso.Traffic", "TrafficHooks", module, EnsureTrafficReference(module));
        var hook = new MethodReference(name, returnType, hookType)
        {
            HasThis = false,
            ExplicitThis = false,
        };
        foreach (var parameterType in parameterTypes)
            hook.Parameters.Add(new ParameterDefinition(parameterType));
        return hook;
    }

    /// <summary>
    /// A signature blob cannot reuse one generic-instance node as both the
    /// return type and a parameter type; Cecil writes the wrong leaf token.
    /// Clone the generic shape for each slot that needs it.
    /// </summary>
    private static TypeReference CloneType(TypeReference type)
    {
        if (type is GenericInstanceType generic)
        {
            var copy = new GenericInstanceType(generic.ElementType);
            foreach (var argument in generic.GenericArguments)
                copy.GenericArguments.Add(CloneType(argument));
            return copy;
        }
        if (type is ArrayType array)
            return new ArrayType(CloneType(array.ElementType), array.Rank);
        return type;
    }

    private static void ReplaceBodyHook(ModuleDefinition module, MethodDefinition method, string hookName)
    {
        method.Body ??= new MethodBody(method);
        var body = method.Body;
        body.Instructions.Clear();
        body.ExceptionHandlers.Clear();
        body.Variables.Clear();
        body.InitLocals = false;

        var il = body.GetILProcessor();
        foreach (var parameter in method.Parameters)
            il.Emit(OpCodes.Ldarg, parameter);
        il.Emit(OpCodes.Call, HookMethod(module, hookName, method.ReturnType,
            method.Parameters.Select(p => p.ParameterType).ToArray()));
        il.Emit(OpCodes.Ret);
    }

    private static void IntervalOverride(ModuleDefinition module, MethodDefinition method, string hookName)
    {
        var body = method.Body ?? throw new InvalidOperationException("method has no body");
        if (method.Parameters.Count < 1)
            throw new InvalidOperationException("interval method has no parameter");
        var il = body.GetILProcessor();
        var first = body.Instructions[0];
        var hook = HookMethod(module, hookName, module.TypeSystem.Double, module.TypeSystem.Double);
        var sequence = new[]
        {
            il.Create(OpCodes.Ldarg, method.Parameters[0]),
            il.Create(OpCodes.Call, hook),
            il.Create(OpCodes.Starg, method.Parameters[0]),
        };
        InsertBeforeRetarget(body, first, sequence);
    }

    private static void AfterStringConcat(ModuleDefinition module, MethodDefinition method, string hookName)
    {
        var body = method.Body ?? throw new InvalidOperationException("method has no body");
        var concat = body.Instructions.FirstOrDefault(i =>
            i.Operand is MethodReference mr &&
            mr.DeclaringType?.FullName == "System.String" &&
            mr.Name == "Concat" &&
            mr.Parameters.Count == 4 &&
            mr.Parameters.All(p => p.ParameterType.FullName == "System.String"))
            ?? throw new InvalidOperationException("4-string Concat call not found");

        var il = body.GetILProcessor();
        var hook = HookMethod(module, hookName, module.TypeSystem.String, module.TypeSystem.String);
        il.InsertAfter(concat, il.Create(OpCodes.Call, hook));
    }

    private static void StatsRowTransform(ModuleDefinition module, MethodDefinition method, string hookName)
    {
        var body = method.Body ?? throw new InvalidOperationException("method has no body");
        var toString = body.Instructions.FirstOrDefault(i =>
            i.Operand is MethodReference mr &&
            mr.DeclaringType?.FullName == "System.Runtime.CompilerServices.DefaultInterpolatedStringHandler" &&
            mr.Name == "ToStringAndClear")
            ?? throw new InvalidOperationException("row value ToStringAndClear not found");
        var target = toString.Next ?? throw new InvalidOperationException("instruction after row value missing");
        if (body.Variables.Count <= 12)
            throw new InvalidOperationException("uT.E locals changed");

        var qn = module.GetType("Q.Qn") ?? throw new InvalidOperationException("Q.Qn not found");
        var zGetter = qn.Methods.First(m => m.Name == "z" && m.Parameters.Count == 0);
        var mGetter = qn.Methods.First(m => m.Name == "m" && m.Parameters.Count == 0);

        var il = body.GetILProcessor();
        var hook = HookMethod(module, hookName, module.TypeSystem.String,
            module.TypeSystem.String, module.TypeSystem.Int32,
            module.TypeSystem.Double, module.TypeSystem.Double);
        var sequence = new[]
        {
            il.Create(OpCodes.Ldloc, body.Variables[12]), // row index 0..2
            il.Create(OpCodes.Ldloca, body.Variables[0]), // Qn snapshot
            il.Create(OpCodes.Call, zGetter),             // used GB
            il.Create(OpCodes.Ldloca, body.Variables[0]),
            il.Create(OpCodes.Call, mGetter),             // total GB
            il.Create(OpCodes.Call, hook),
        };
        InsertBeforeRetarget(body, target, sequence);
    }

    private static void OverlayTuplePost(ModuleDefinition module, MethodDefinition method, string hookName)
    {
        var body = method.Body ?? throw new InvalidOperationException("method has no body");
        var builder = module.GetType("u.ut")?.Methods.FirstOrDefault(m =>
            m.Name == "y" && m.Parameters.Count == 3 &&
            m.Parameters[0].ParameterType.FullName == "Miso.Core.Diagnostics.OverlayItem" &&
            m.Parameters[1].ParameterType.FullName == "u.uq" &&
            m.Parameters[2].ParameterType.FullName == "Q.Qn")
            ?? throw new InvalidOperationException("overlay builder not found");

        var call = body.Instructions.FirstOrDefault(i =>
            i.Operand is MethodReference mr &&
            mr.DeclaringType?.FullName == "u.ut" &&
            mr.Name == "y" &&
            mr.Parameters.Count == 3 &&
            mr.Parameters[0].ParameterType.FullName == "Miso.Core.Diagnostics.OverlayItem" &&
            mr.Parameters[1].ParameterType.FullName == "u.uq" &&
            mr.Parameters[2].ParameterType.FullName == "Q.Qn")
            ?? throw new InvalidOperationException("overlay builder call not found");
        if (body.Variables.Count <= 17)
            throw new InvalidOperationException("overlay locals changed");

        var qn = module.GetType("Q.Qn") ?? throw new InvalidOperationException("Q.Qn not found");
        var zGetter = qn.Methods.First(m => m.Name == "z" && m.Parameters.Count == 0);
        var mGetter = qn.Methods.First(m => m.Name == "m" && m.Parameters.Count == 0);

        var il = body.GetILProcessor();
        var hook = HookMethod(module, hookName, CloneType(builder.ReturnType),
            CloneType(builder.ReturnType), module.TypeSystem.Int32,
            module.TypeSystem.Double, module.TypeSystem.Double);
        var sequence = new[]
        {
            il.Create(OpCodes.Ldloc, body.Variables[17]), // OverlayItem kind
            il.Create(OpCodes.Ldloca, body.Variables[2]), // Qn snapshot
            il.Create(OpCodes.Call, zGetter),
            il.Create(OpCodes.Ldloca, body.Variables[2]),
            il.Create(OpCodes.Call, mGetter),
            il.Create(OpCodes.Call, hook),
        };
        Instruction cursor = call;
        foreach (var instruction in sequence)
        {
            il.InsertAfter(cursor, instruction);
            cursor = instruction;
        }
    }

    private static void OverlayOrder(ModuleDefinition module, MethodDefinition method, string hookName)
    {
        var body = method.Body ?? throw new InvalidOperationException("method has no body");
        var anchor = body.Instructions.FirstOrDefault(i =>
            i.Operand is FieldReference fr &&
            fr.DeclaringType?.FullName == "m.mM" &&
            fr.Name == "eY")
            ?? throw new InvalidOperationException("mM.eY load not found");
        var arrayType = ((FieldReference)anchor.Operand).FieldType;

        var il = body.GetILProcessor();
        var hook = HookMethod(module, hookName, module.TypeSystem.Object, module.TypeSystem.Object);
        var call = il.Create(OpCodes.Call, hook);
        var cast = il.Create(OpCodes.Castclass, arrayType);
        il.InsertAfter(anchor, call);
        il.InsertAfter(call, cast);
    }

    private static void AttachSettings(ModuleDefinition module, MethodDefinition method, string hookName)
    {
        var body = method.Body ?? throw new InvalidOperationException("method has no body");
        var anchor = body.Instructions.FirstOrDefault(i =>
            i.Operand is FieldReference fr &&
            fr.DeclaringType?.FullName == "o.ov/lS" &&
            fr.Name == "UFS")
            ?? throw new InvalidOperationException("lS.UFS store not found");
        if (body.Variables.Count == 0)
            throw new InvalidOperationException("ov.O has no locals");

        var il = body.GetILProcessor();
        var hook = HookMethod(module, hookName, module.TypeSystem.Void, module.TypeSystem.Object);
        var load = il.Create(OpCodes.Ldloc, body.Variables[0]);
        var call = il.Create(OpCodes.Call, hook);
        il.InsertAfter(anchor, load);
        il.InsertAfter(load, call);
    }

    private static TypeDefinition ResolveCoreType(ModuleDefinition module, string fullName)
    {
        TypeDefinition? local = module.GetType(fullName);
        if (local != null) return local;
        var reference = module.AssemblyReferences.FirstOrDefault(r => r.Name == "Miso.Core")
            ?? throw new InvalidOperationException("Miso.Core reference not found");
        var assembly = module.AssemblyResolver.Resolve(reference);
        return assembly.MainModule.GetType(fullName)
            ?? throw new InvalidOperationException(fullName + " not found");
    }

    private static void AddTaskbarSlot(ModuleDefinition module, MethodDefinition method, string hookName)
    {
        var body = method.Body ?? throw new InvalidOperationException("method has no body");
        var fcCtor = ResolveCoreType(module, "f.fc").Methods.FirstOrDefault(m => m.IsConstructor && m.Parameters.Count == 3)
            ?? throw new InvalidOperationException("fc ctor not found");

        // The Extra index-1 slot is the only newobj fc preceded by ldc.i4.1.
        int anchorIndex = -1;
        for (int i = 1; i < body.Instructions.Count; i++)
        {
            if (body.Instructions[i].OpCode == OpCodes.Newobj
                && body.Instructions[i].Operand is MethodReference mr
                && mr.DeclaringType?.FullName == "f.fc"
                && body.Instructions[i - 1].OpCode == OpCodes.Ldc_I4
                && body.Instructions[i - 1].Operand is int one && one == 1)
            {
                anchorIndex = i;
                break;
            }
        }
        if (anchorIndex < 0)
            throw new InvalidOperationException("Extra index-1 slot not found");

        var addCall = body.Instructions[anchorIndex + 1];
        if (addCall.Operand is not MethodReference addRef || addRef.Name != "Add")
            throw new InvalidOperationException("Extra slot Add call not found");

        var listVar = body.Variables.FirstOrDefault(v => v.VariableType.FullName.StartsWith("System.Collections.Generic.List`1<f.fc>", StringComparison.Ordinal))
            ?? throw new InvalidOperationException("slot list local not found");

        // The Extra index-1 slot is guarded by a null check, so insert after the
        // whole Extra block at the start of the tray loop, and retarget the
        // branch that jumps past the Extra block to include our slot.
        int joinIndex = -1;
        for (int i = anchorIndex + 2; i < body.Instructions.Count - 2; i++)
        {
            if (body.Instructions[i].OpCode == OpCodes.Ldc_I4
                && body.Instructions[i].Operand is int zero && zero == 0
                && body.Instructions[i + 1].OpCode == OpCodes.Stloc
                && body.Instructions[i + 2].OpCode == OpCodes.Br)
            {
                joinIndex = i;
                break;
            }
        }
        if (joinIndex < 0)
            throw new InvalidOperationException("slot insertion point not found");

        var il = body.GetILProcessor();
        var hook = HookMethod(module, hookName, module.TypeSystem.Single);
        var seq = new[]
        {
            il.Create(OpCodes.Ldloc, listVar),
            il.Create(OpCodes.Ldc_I4_3), // TaskbarSlotKind.Extra
            il.Create(OpCodes.Call, hook),
            il.Create(OpCodes.Ldc_I4_2),
            il.Create(OpCodes.Newobj, module.ImportReference(fcCtor)),
            il.Create(OpCodes.Callvirt, module.ImportReference(addRef)),
        };
        InsertBeforeRetarget(body, body.Instructions[joinIndex], seq);
    }

    private static void TaskbarDraw(ModuleDefinition module, MethodDefinition method, string hookName, bool returnsBool)
    {
        var body = method.Body ?? throw new InvalidOperationException("method has no body");
        if (method.Parameters.Count != 5)
            throw new InvalidOperationException("taskbar draw signature changed");
        if (body.Instructions.Count == 0)
            throw new InvalidOperationException("taskbar draw body missing");

        var fcType = ResolveCoreType(module, "f.fc");
        var fcKind = fcType.Methods.First(m => m.Name == "y" && m.Parameters.Count == 0);
        var fcIndex = fcType.Methods.First(m => m.Name == "f" && m.Parameters.Count == 0);
        var avType = method.DeclaringType;
        var color = avType.Methods.FirstOrDefault(m => m.IsStatic && m.Name == "Q" && m.Parameters.Count == 0 && m.ReturnType.FullName == "SkiaSharp.SKColor")
            ?? throw new InvalidOperationException("av.Q color getter not found");

        var first = body.Instructions[0];
        var il = body.GetILProcessor();
        var hook = HookMethod(module, hookName, module.TypeSystem.Void,
            method.Parameters[0].ParameterType,
            method.Parameters[2].ParameterType,
            color.ReturnType);

        var seq = new List<Instruction>
        {
            il.Create(OpCodes.Ldarga, method.Parameters[1]),
            il.Create(OpCodes.Call, module.ImportReference(fcKind)),
            il.Create(OpCodes.Ldc_I4_3),
            il.Create(OpCodes.Bne_Un, first),
            il.Create(OpCodes.Ldarga, method.Parameters[1]),
            il.Create(OpCodes.Call, module.ImportReference(fcIndex)),
            il.Create(OpCodes.Ldc_I4_2),
            il.Create(OpCodes.Bne_Un, first),
            il.Create(OpCodes.Ldarg, method.Parameters[0]),
            il.Create(OpCodes.Ldarg, method.Parameters[2]),
            il.Create(OpCodes.Call, module.ImportReference(color)),
            il.Create(OpCodes.Call, hook),
        };
        if (returnsBool)
            seq.Add(il.Create(OpCodes.Ldc_I4_1));
        seq.Add(il.Create(OpCodes.Ret));

        Instruction seq0 = seq[0];
        Retarget(body, first, seq0);
        foreach (var instruction in seq)
            il.InsertBefore(first, instruction);
        // InsertBefore placed all instructions in order before `first`; the
        // first sequence instruction is now at the head of the list.
    }

    private static void TaskbarClickGuard(ModuleDefinition module, MethodDefinition method, string hookName)
    {
        var body = method.Body ?? throw new InvalidOperationException("method has no body");
        var fcType = ResolveCoreType(module, "f.fc");
        var fcKind = fcType.Methods.First(m => m.Name == "y" && m.Parameters.Count == 0);
        var fcLocal = body.Variables.FirstOrDefault(v => v.VariableType.FullName == "f.fc")
            ?? throw new InvalidOperationException("taskbar slot local not found");

        int anchorIndex = -1;
        for (int i = 0; i < body.Instructions.Count - 1; i++)
        {
            if ((body.Instructions[i].OpCode == OpCodes.Ldloca || body.Instructions[i].OpCode == OpCodes.Ldloc)
                && body.Instructions[i].Operand is VariableDefinition v && v == fcLocal
                && body.Instructions[i + 1].OpCode == OpCodes.Call
                && body.Instructions[i + 1].Operand is MethodReference mr && mr.Name == "y"
                && mr.DeclaringType?.FullName == "f.fc")
            {
                anchorIndex = i;
                break;
            }
        }
        if (anchorIndex < 0)
            throw new InvalidOperationException("taskbar slot check not found");

        Instruction target = body.Instructions[anchorIndex];
        var il = body.GetILProcessor();
        var hook = HookMethod(module, hookName, module.TypeSystem.Boolean, module.ImportReference(fcType));
        var seq = new[]
        {
            il.Create(OpCodes.Ldloc, fcLocal),
            il.Create(OpCodes.Call, hook),
            il.Create(OpCodes.Brfalse, target),
            il.Create(OpCodes.Ret),
        };
        foreach (var instruction in seq)
            il.InsertBefore(target, instruction);
    }

    private static void TaskbarTooltipGuard(ModuleDefinition module, MethodDefinition method, string hookName)
    {
        var body = method.Body ?? throw new InvalidOperationException("method has no body");
        var fcType = ResolveCoreType(module, "f.fc");
        var first = body.Instructions[0];
        var il = body.GetILProcessor();
        var hook = HookMethod(module, hookName, module.TypeSystem.Boolean, module.ImportReference(fcType));
        var seq = new[]
        {
            il.Create(OpCodes.Ldarg, method.Parameters[0]),
            il.Create(OpCodes.Call, hook),
            il.Create(OpCodes.Brfalse, first),
            il.Create(OpCodes.Ldnull),
            il.Create(OpCodes.Ret),
        };
        foreach (var instruction in seq)
            il.InsertBefore(first, instruction);
    }

    private static void PetPixelColor(ModuleDefinition module, MethodDefinition method, string hookName)
    {
        var body = method.Body ?? throw new InvalidOperationException("method has no body");
        var draw = body.Instructions.FirstOrDefault(i =>
            i.Operand is MethodReference mr &&
            mr.DeclaringType?.FullName == "SkiaSharp.SKCanvas" &&
            mr.Name == "DrawRect" &&
            mr.Parameters.Count == 5)
            ?? throw new InvalidOperationException("pet DrawRect call not found");
        if (body.Variables.Count <= 14)
            throw new InvalidOperationException("pet render locals changed");
        if (method.Parameters.Count != 6)
            throw new InvalidOperationException("pet render signature changed");

        var fyJ = method.DeclaringType.Fields.FirstOrDefault(f => f.Name == "fyJ")
            ?? throw new InvalidOperationException("uT.fyJ paint field not found");
        var skPaint = fyJ.FieldType.Resolve()
            ?? throw new InvalidOperationException("SkiaSharp.SKPaint did not resolve");
        var getColor = skPaint.Methods.FirstOrDefault(m => m.Name == "get_Color" && m.Parameters.Count == 0)
            ?? throw new InvalidOperationException("SKPaint.get_Color not found");
        var setColor = skPaint.Methods.FirstOrDefault(m => m.Name == "set_Color" && m.Parameters.Count == 1)
            ?? throw new InvalidOperationException("SKPaint.set_Color not found");

        var stateType = method.Parameters[4].ParameterType.Resolve()
            ?? throw new InvalidOperationException("l.lG did not resolve");
        var isFlipped = stateType.Methods.FirstOrDefault(m =>
            m.Name == "l" && m.Parameters.Count == 0 && m.ReturnType.FullName == "System.Boolean")
            ?? throw new InvalidOperationException("lG flip getter not found");
        var getAction = stateType.Methods.FirstOrDefault(m =>
            m.Name == "f" && m.Parameters.Count == 0 && m.ReturnType.FullName == "Miso.Core.Widgets.PetAction")
            ?? throw new InvalidOperationException("lG action getter not found");
        var getFrame = stateType.Methods.FirstOrDefault(m =>
            m.Name == "O" && m.Parameters.Count == 0 && m.ReturnType.FullName == "System.Int32")
            ?? throw new InvalidOperationException("lG frame getter not found");

        var skColor = module.ImportReference(getColor.ReturnType);
        var hook = HookMethod(module, hookName, CloneType(skColor),
            module.TypeSystem.Int32,
            module.TypeSystem.Int32,
            module.TypeSystem.Boolean,
            module.TypeSystem.Int32,
            module.TypeSystem.Int32,
            module.TypeSystem.Int32,
            module.TypeSystem.Single,
            CloneType(skColor));

        var paintField = module.ImportReference(fyJ);
        var stateArg = method.Parameters[4];
        var il = body.GetILProcessor();
        var sequence = new[]
        {
            il.Create(OpCodes.Ldarg_0),
            il.Create(OpCodes.Ldfld, paintField),
            il.Create(OpCodes.Ldloc, body.Variables[12]),
            il.Create(OpCodes.Ldloc, body.Variables[14]),
            il.Create(OpCodes.Ldarga, stateArg),
            il.Create(OpCodes.Call, module.ImportReference(isFlipped)),
            il.Create(OpCodes.Ldarga, stateArg),
            il.Create(OpCodes.Call, module.ImportReference(getAction)),
            il.Create(OpCodes.Ldarga, stateArg),
            il.Create(OpCodes.Call, module.ImportReference(getFrame)),
            il.Create(OpCodes.Ldarg, method.Parameters[3]),
            il.Create(OpCodes.Ldarg, method.Parameters[5]),
            il.Create(OpCodes.Ldarg_0),
            il.Create(OpCodes.Ldfld, paintField),
            il.Create(OpCodes.Callvirt, module.ImportReference(getColor)),
            il.Create(OpCodes.Call, hook),
            il.Create(OpCodes.Callvirt, module.ImportReference(setColor)),
        };
        foreach (var instruction in sequence)
            il.InsertBefore(draw, instruction);
    }

    private static void PetActionPassThrough(MethodDefinition method)
    {
        var body = method.Body ?? throw new InvalidOperationException("method has no body");
        var ins = body.Instructions;
        for (int i = 0; i < ins.Count - 1; i++)
        {
            bool isWalkValue = ins[i].OpCode == OpCodes.Ldc_I4_1
                || (ins[i].OpCode == OpCodes.Ldc_I4 && ins[i].Operand is int one && one == 1);
            bool isCompare = ins[i + 1].OpCode == OpCodes.Beq || ins[i + 1].OpCode == OpCodes.Beq_S;
            if (!isWalkValue || !isCompare)
                continue;

            // Conditional was "== Walk -> Sit". Pop the compared value and fall
            // into the else branch, which reloads the original action.
            ins[i].OpCode = OpCodes.Pop;
            ins[i].Operand = null;
            ins[i + 1].OpCode = OpCodes.Nop;
            ins[i + 1].Operand = null;
            return;
        }
        throw new InvalidOperationException("walk-to-sit branch not found");
    }

    private static void DefaultIdleFaceHook(ModuleDefinition module, MethodDefinition method, string hookName)
    {
        var body = method.Body ?? throw new InvalidOperationException("method has no body");
        var store = body.Instructions.FirstOrDefault(i =>
            i.OpCode == OpCodes.Stfld &&
            i.Operand is FieldReference fr &&
            fr.DeclaringType?.FullName == "a.aO" &&
            fr.Name == "lfa")
            ?? throw new InvalidOperationException("aO.lfa store not found");

        // The constructor pushes the default string right before storing it.
        var load = store.Previous
            ?? throw new InvalidOperationException("aO.lfa default call missing");
        if (load.OpCode != OpCodes.Call
            || load.Operand is not MethodReference getter
            || getter.ReturnType.FullName != "System.String"
            || getter.Parameters.Count != 0)
            throw new InvalidOperationException("aO.lfa default is not a string getter call");

        var il = body.GetILProcessor();
        var hook = HookMethod(module, hookName, module.TypeSystem.String, module.TypeSystem.String);
        il.InsertAfter(load, il.Create(OpCodes.Call, hook));
    }

    private static void InsertBeforeRetarget(MethodBody body, Instruction target, Instruction[] sequence)
    {
        var il = body.GetILProcessor();
        foreach (var instruction in sequence)
            il.InsertBefore(target, instruction);
        Retarget(body, target, sequence[0]);
    }

    private static void Retarget(MethodBody body, Instruction oldTarget, Instruction newTarget)
    {
        foreach (var instruction in body.Instructions)
        {
            if (ReferenceEquals(instruction.Operand, oldTarget))
                instruction.Operand = newTarget;
            else if (instruction.Operand is Instruction[] targets)
            {
                for (int i = 0; i < targets.Length; i++)
                    if (ReferenceEquals(targets[i], oldTarget))
                        targets[i] = newTarget;
            }
        }
        foreach (var handler in body.ExceptionHandlers)
        {
            if (ReferenceEquals(handler.TryStart, oldTarget)) handler.TryStart = newTarget;
            if (ReferenceEquals(handler.TryEnd, oldTarget)) handler.TryEnd = newTarget;
            if (ReferenceEquals(handler.HandlerStart, oldTarget)) handler.HandlerStart = newTarget;
            if (ReferenceEquals(handler.HandlerEnd, oldTarget)) handler.HandlerEnd = newTarget;
            if (ReferenceEquals(handler.FilterStart, oldTarget)) handler.FilterStart = newTarget;
        }
    }

    /// <summary>
    /// The app is self-contained, so the host builds its assembly list from
    /// Miso.deps.json. A DLL that is merely sitting in the folder is never
    /// probed; the manifest has to name it. Adds Miso.Traffic to both the
    /// runtime target and the libraries table.
    /// </summary>
    private static void PatchDepsJson(string destDir, Action<string> say)
    {
        const string libKey = "Miso.Traffic/1.0.0";
        string path = Path.Combine(destDir, "Miso.deps.json");
        if (!File.Exists(path))
            throw new InvalidOperationException("Miso.deps.json is missing");

        if (JsonNode.Parse(File.ReadAllText(path)) is not JsonObject root)
            throw new InvalidOperationException("Miso.deps.json is not an object");
        if (root["targets"] is not JsonObject targets)
            throw new InvalidOperationException("Miso.deps.json has no targets");
        if (root["libraries"] is not JsonObject libraries)
            throw new InvalidOperationException("Miso.deps.json has no libraries");

        string coreVersion = "0.5.136";
        foreach (var pair in libraries)
        {
            if (pair.Key.StartsWith("Miso.Core/", StringComparison.Ordinal))
            {
                coreVersion = pair.Key.Substring("Miso.Core/".Length);
                break;
            }
        }

        int touched = 0;
        foreach (var target in targets)
        {
            if (target.Value is not JsonObject entries)
                continue;
            // Only the target that carries the app itself; the legacy empty
            // target stays empty.
            bool carriesApp = false;
            foreach (var entry in entries)
            {
                if (entry.Key.StartsWith("Miso/", StringComparison.Ordinal))
                {
                    carriesApp = true;
                    break;
                }
            }
            if (!carriesApp || entries.ContainsKey(libKey))
                continue;

            entries[libKey] = new JsonObject
            {
                ["runtime"] = new JsonObject { ["Miso.Traffic.dll"] = new JsonObject() },
                ["dependencies"] = new JsonObject { ["Miso.Core"] = coreVersion },
            };
            touched++;
        }

        if (touched == 0)
            throw new InvalidOperationException("Miso.deps.json has no runtime target for Miso");

        libraries[libKey] = new JsonObject
        {
            ["type"] = "project",
            ["serviceable"] = false,
            ["sha512"] = "",
        };

        string json = root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(path, json);
        say($"  deps Miso.Traffic/1.0.0 registered in Miso.deps.json");
    }

    private static void StageTrafficHelper(string destDir, Action<string> say)
    {
        const string name = "Miso.Traffic.dll";
        using var stream = typeof(Patcher).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException("embedded " + name + " is missing");
        string path = Path.Combine(destDir, name);
        using (var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
            stream.CopyTo(file);
        say($"  staged {name} ({new FileInfo(path).Length} bytes)");
    }

    private static void CopyTree(string src, string dst, Action<string> say)
    {
        Directory.CreateDirectory(dst);

        int dirs = 0;
        foreach (string dir in Directory.GetDirectories(src, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(Path.Combine(dst, Path.GetRelativePath(src, dir)));
            dirs++;
        }

        int files = 0;
        foreach (string file in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
        {
            string target = Path.Combine(dst, Path.GetRelativePath(src, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
            files++;

            // A 300 MB payload is one long silence otherwise.
            if (files % 64 == 0) say($"  {files} files copied");
        }

        say($"  {files} files, {dirs} folders");
    }

    /// <summary>
    /// Replaces the first call to <paramref name="target"/> with a constant true,
    /// leaving the rest of the method - and every other caller in the assembly -
    /// exactly as it was. Branch targets are fixed up by the IL processor.
    /// </summary>
    private static bool ForceCallTrue(MethodDefinition method, string target)
    {
        var body = method.Body;
        if (body is null) return false;

        var hit = body.Instructions.FirstOrDefault(i =>
            i.Operand is MethodReference mr &&
            string.Equals(mr.DeclaringType?.FullName + "::" + mr.Name, target, StringComparison.Ordinal));

        if (hit is null) return false;

        // The call pushed exactly one bool; ldc.i4.1 pushes the same shape, so
        // nothing else in the stack balance has to move.
        var il = body.GetILProcessor();
        il.Replace(hit, il.Create(OpCodes.Ldc_I4_1));
        return true;
    }

    private static bool PathsEqual(string a, string b)
    {
        try
        {
            return string.Equals(
                Path.GetFullPath(a).TrimEnd('\\'),
                Path.GetFullPath(b).TrimEnd('\\'),
                StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    private static string FileVersionInfoSafe(string exe)
    {
        try
        {
            var v = System.Diagnostics.FileVersionInfo.GetVersionInfo(exe);
            return string.IsNullOrWhiteSpace(v.FileVersion) ? v.ProductVersion ?? "unknown" : v.FileVersion!;
        }
        catch { return "unknown"; }
    }

    public static string FormatSize(long bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / (double)(1L << 30):0.00} GB",
        >= 1L << 20 => $"{bytes / (double)(1L << 20):0.0} MB",
        >= 1L << 10 => $"{bytes / (double)(1L << 10):0} KB",
        _ => $"{bytes} B",
    };

    private enum PatchKind
    {
        False,
        One,
        Identity,
        FullVerdict,
        Void,
        CallTrue,
        ReplaceBodyHook,
        IntervalOverride,
        AfterStringConcat,
        StatsRowTransform,
        OverlayTuplePost,
        OverlayOrder,
        AttachSettings,
        AddTaskbarSlot,
        TaskbarDraw,
        TaskbarDrawVertical,
        TaskbarClickGuard,
        TaskbarTooltipGuard,
        PetPixelColor,
        PetActionPassThrough,
        DefaultIdleFace,
    }

    private sealed record PatchSpec(
        string Assembly,
        string TypeFullName,
        string Method,
        string[] Parameters,
        PatchKind Kind,
        string? CallTarget = null);
}

/// <summary>What a candidate source folder turned out to be.</summary>
public sealed class PayloadInfo
{
    public string Directory { get; set; } = "";
    public string? ExePath { get; set; }
    public string? Version { get; set; }
    public int FileCount { get; set; }
    public long Bytes { get; set; }
    public bool Usable { get; set; }
    public string? Problem { get; set; }
}

/// <summary>What happened during a patch run.</summary>
public sealed class PatchReport
{
    public int Applied { get; set; }
    public int Failed { get; set; }
    public bool Succeeded { get; set; }
    public string? Error { get; set; }
    public List<string> Log { get; } = [];
}
