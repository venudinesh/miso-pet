using System.Text;
using System.Text.RegularExpressions;
using Mono.Cecil;
using Mono.Cecil.Cil;

// Pet art / IL dumper for Miso.dll (scratch inspection tool).
// Usage:
//   PetDump <Miso.dll> --ilpet                 IL of u.ut methods taking PetKind
//   PetDump <Miso.dll> --art <methodRegex>     decoded 14-char art rows
//   PetDump <Miso.dll> <methodRegex>           decoded string table entries
string file = args[0];
string mode = args.Length > 1 ? args[1] : ".";

var resolver = new DefaultAssemblyResolver();
resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
var asm = AssemblyDefinition.ReadAssembly(file, new ReaderParameters { AssemblyResolver = resolver });

if (mode == "--il")
{
    string typeName = args[2];
    string methodName = args[3];
    foreach (var t in asm.MainModule.Types)
    {
        if (t.FullName != typeName) continue;
        foreach (var m in t.Methods)
        {
            if (m.Name != methodName) continue;
            Console.WriteLine($"=== {m.FullName}");
            Console.WriteLine("params: " + string.Join(", ", m.Parameters.Select(p => $"{p.Index} {p.Name} {p.ParameterType.Name}")));
            foreach (var v in m.Body.Variables) Console.WriteLine($"  local {v.Index} {v.VariableType.Name}");
            foreach (var i in m.Body.Instructions)
                Console.WriteLine($"  IL_{i.Offset:x4} {i.OpCode.Name,-14} {FormatOperand(i.Operand)}");
        }
    }
    return 0;
}

if (mode == "--ilpet")
{
    foreach (var t in asm.MainModule.Types)
    {
        if (t.FullName != "u.ut") continue;
        foreach (var m in t.Methods)
        {
            if (!m.Parameters.Any(p => p.ParameterType.FullName.Contains("PetKind"))) continue;
            Console.WriteLine($"=== {m.FullName}");
            Console.WriteLine("params: " + string.Join(", ", m.Parameters.Select(p => $"{p.Index} {p.Name} {p.ParameterType.Name}")));
            foreach (var v in m.Body.Variables) Console.WriteLine($"  local {v.Index} {v.VariableType.Name}");
            foreach (var i in m.Body.Instructions)
                Console.WriteLine($"  IL_{i.Offset:x4} {i.OpCode.Name,-14} {FormatOperand(i.Operand)}");
        }
    }
    return 0;
}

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

TypeDefinition? tableType = AllTypes(asm.MainModule).FirstOrDefault(t => t.Methods.Any(mm => mm.Name == "lhd"));
if (tableType is null) { Console.Error.WriteLine("string table type not found"); return 1; }
FieldDefinition? dataField = tableType.Fields.FirstOrDefault(f => f.InitialValue is { Length: > 1000 });
if (dataField is null) { Console.Error.WriteLine("no data"); return 1; }

byte[] raw = (byte[])dataField.InitialValue.Clone();
for (int i = 0; i < raw.Length; i++)
    raw[i] = (byte)(raw[i] ^ i ^ 0xAA);

bool artOnly = mode == "--art";
string methodFilter = artOnly ? args[2] : mode;
var rx = new Regex(methodFilter);
var artRx = new Regex("^[#.]+$");
foreach (var m in tableType.Methods)
{
    if (!rx.IsMatch(m.Name)) continue;
    var ins = m.Body?.Instructions;
    if (ins is null) continue;
    for (int k = 0; k < ins.Count; k++)
    {
        if (ins[k].OpCode != OpCodes.Call) continue;
        if (ins[k].Operand is not MethodReference mr || mr.Name != "6" || mr.Parameters.Count != 3) continue;
        if (ins[k - 1].OpCode != OpCodes.Ldc_I4 || ins[k - 2].OpCode != OpCodes.Ldc_I4) continue;
        int len = (int)ins[k - 1].Operand!;
        int off = (int)ins[k - 2].Operand!;
        string text = Encoding.UTF8.GetString(raw, off, len);
        if (artOnly)
        {
            if (!artRx.IsMatch(text)) continue;
            Console.WriteLine($"{m.Name}\t{len}\t{text}");
        }
        else
        {
            Console.WriteLine($"{m.Name}\t{len}\t{text.Replace("\r", "\\r").Replace("\n", "\\n")}");
        }
    }
}
return 0;

static string FormatOperand(object? o) => o switch
{
    null => "",
    Instruction target => $"IL_{target.Offset:x4}",
    _ => o.ToString() ?? "",
};
