using Mono.Cecil;
using Mono.Cecil.Cil;

// Scratch inspection tool. Usage:
//   Dump <assembly> types <regex>        - type + member index
//   Dump <assembly> find <regex>         - methods whose IL or name matches
//   Dump <assembly> il <typeRegex> <methodRegex>  - full IL listing

string file = args[0];
string mode = args.Length > 1 ? args[1] : "types";

var resolver = new DefaultAssemblyResolver();
resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
var asm = AssemblyDefinition.ReadAssembly(file, new ReaderParameters { AssemblyResolver = resolver });

IEnumerable<TypeDefinition> AllTypes(ModuleDefinition m)
{
    foreach (var t in m.Types)
    {
        yield return t;
        foreach (var n in Nested(t)) yield return n;
    }
    static IEnumerable<TypeDefinition> Nested(TypeDefinition t)
    {
        foreach (var c in t.NestedTypes)
        {
            yield return c;
            foreach (var n in Nested(c)) yield return n;
        }
    }
}

IEnumerable<MethodDefinition> AllMethods(ModuleDefinition m) =>
    AllTypes(m).SelectMany(t => t.Methods);

string OperandText(Instruction i) => i.Operand switch
{
    null => "",
    string s => "\"" + s + "\"",
    MethodReference mr => mr.FullName,
    FieldReference fr => fr.FullName,
    TypeReference tr => tr.FullName,
    Instruction target => $"IL_{target.Offset:x4}",
    _ => i.Operand.ToString() ?? "",
};

switch (mode)
{
    case "types":
    {
        var rx = new System.Text.RegularExpressions.Regex(args[2], System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        foreach (var t in AllTypes(asm.MainModule).Where(t => rx.IsMatch(t.FullName)))
        {
            Console.WriteLine($"type {t.FullName}  base={t.BaseType?.Name}  fields={t.Fields.Count} methods={t.Methods.Count}");
            foreach (var f in t.Fields) Console.WriteLine($"   f {f.FieldType.Name} {f.Name}");
            foreach (var m in t.Methods) Console.WriteLine($"   m {m.ReturnType.Name} {m.Name}({string.Join(", ", m.Parameters.Select(p => p.ParameterType.Name))})");
            foreach (var p in t.Properties) Console.WriteLine($"   p {p.PropertyType.Name} {p.Name}");
        }
        break;
    }

    case "find":
    {
        var rx = new System.Text.RegularExpressions.Regex(args[2], System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        foreach (var m in AllMethods(asm.MainModule))
        {
            bool hit = rx.IsMatch(m.FullName);
            if (!hit)
            {
                foreach (var i in m.Body?.Instructions ?? [])
                    if (rx.IsMatch(OperandText(i))) { hit = true; break; }
            }
            if (!hit) continue;
            Console.WriteLine($"{m.FullName}   [{m.DeclaringType.FullName}]");
        }
        break;
    }

    case "il":
    {
        var trx = new System.Text.RegularExpressions.Regex(args[2], System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var mrx = new System.Text.RegularExpressions.Regex(args[3], System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        foreach (var m in AllMethods(asm.MainModule))
        {
            if (!trx.IsMatch(m.DeclaringType.FullName) || !mrx.IsMatch(m.Name)) continue;
            Console.WriteLine($"=== {m.FullName}");
            if (m.Body is null) { Console.WriteLine("  (no body)"); continue; }
            foreach (var v in m.Body.Variables) Console.WriteLine($"  v {v.Index} {v.VariableType.Name}");
            foreach (var i in m.Body.Instructions)
                Console.WriteLine($"  IL_{i.Offset:x4}  {i.OpCode.Name,-12} {OperandText(i)}");
            foreach (var h in m.Body.ExceptionHandlers)
                Console.WriteLine($"  eh {h.HandlerType} try IL_{h.TryStart?.Offset:x4}-IL_{h.TryEnd?.Offset:x4} handler IL_{h.HandlerStart?.Offset:x4}");
        }
        break;
    }

    case "strings":
    {
        var rx = new System.Text.RegularExpressions.Regex(args[2], System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        foreach (var m in AllMethods(asm.MainModule))
            foreach (var i in m.Body?.Instructions ?? [])
                if (i.Operand is string s && rx.IsMatch(s))
                    Console.WriteLine($"{m.FullName}\n    \"{s}\"");
        break;
    }
}
