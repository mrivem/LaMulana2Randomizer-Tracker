// Compara la estructura de dos assemblies .NET: tipos, metodos (con su firma cruda) y
// tamano del IL. Sirve para verificar que el mod compilado desde el source, una vez
// parcheado con MonoMod, es equivalente al que trae el release oficial.
//
//   dotnet run -- <a.dll> <b.dll> [--il]     (--il tambien compara el tamano del IL)
// Exit code: 0 si son equivalentes, 1 si hay diferencias.
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

static Dictionary<string, int> Dump(string path)
{
    using var fs = File.OpenRead(path);
    using var pe = new PEReader(fs);
    var md = pe.GetMetadataReader();
    var result = new Dictionary<string, int>();
    foreach (var th in md.TypeDefinitions)
    {
        var t = md.GetTypeDefinition(th);
        string tn = md.GetString(t.Namespace) + "." + md.GetString(t.Name);
        if (!t.GetDeclaringType().IsNil)
            tn = md.GetString(md.GetTypeDefinition(t.GetDeclaringType()).Name) + "/" + tn;
        result[$"T {tn}"] = 0;
        foreach (var mh in t.GetMethods())
        {
            var m = md.GetMethodDefinition(mh);
            var ms = m.DecodeSignature(new Names(md), null);
            var sig = $"{ms.ReturnType}({string.Join(",", ms.ParameterTypes)})";
            int il = m.RelativeVirtualAddress == 0 ? 0 : pe.GetMethodBody(m.RelativeVirtualAddress).Size;
            result[$"M {tn}::{md.GetString(m.Name)} {sig}"] = il;
        }
        foreach (var fh in t.GetFields())
        {
            var f = md.GetFieldDefinition(fh);
            result[$"F {tn}::{md.GetString(f.Name)} : {f.DecodeSignature(new Names(md), null)}"] = 0;
        }
    }
    return result;
}

// Modo inspeccion: AsmDiff --dump <a.dll> <regex de tipo>  -> lista miembros de los tipos que matchean
if (args.Length == 3 && args[0] == "--dump")
{
    var rx = new System.Text.RegularExpressions.Regex(args[2]);
    foreach (var k in Dump(args[1]).Keys.Where(k => rx.IsMatch(k.Split(' ', 3)[1].Split("::")[0])).OrderBy(x => x))
        Console.WriteLine(k);
    return 0;
}
if (args.Length < 2) { Console.Error.WriteLine("uso: AsmDiff a.dll b.dll [--il]"); return 2; }
bool il = args.Contains("--il");
var a = Dump(args[0]); var b = Dump(args[1]);
int diffs = 0;
foreach (var k in a.Keys.Except(b.Keys).OrderBy(x => x)) { Console.WriteLine($"- {k}"); diffs++; }
foreach (var k in b.Keys.Except(a.Keys).OrderBy(x => x)) { Console.WriteLine($"+ {k}"); diffs++; }
if (il)
    foreach (var k in a.Keys.Intersect(b.Keys).Where(k => a[k] != b[k]).OrderBy(x => x))
    { Console.WriteLine($"~ {k}  IL {a[k]} -> {b[k]}"); diffs++; }
Console.WriteLine($"{a.Count} vs {b.Count} miembros, {diffs} diferencias");
return diffs == 0 ? 0 : 1;

// Decodifica firmas a nombres de tipo: los tokens crudos cambian entre assemblies aunque
// el metodo sea el mismo, asi que comparar bytes da falsos positivos.
sealed class Names(MetadataReader _) : ISignatureTypeProvider<string, object?>
{
    public string GetPrimitiveType(PrimitiveTypeCode c) => c.ToString();
    public string GetTypeFromDefinition(MetadataReader r, TypeDefinitionHandle h, byte k)
    { var t = r.GetTypeDefinition(h); return r.GetString(t.Namespace) + "." + r.GetString(t.Name); }
    public string GetTypeFromReference(MetadataReader r, TypeReferenceHandle h, byte k)
    { var t = r.GetTypeReference(h); return r.GetString(t.Namespace) + "." + r.GetString(t.Name); }
    public string GetTypeFromSpecification(MetadataReader r, object? g, TypeSpecificationHandle h, byte k)
        => r.GetTypeSpecification(h).DecodeSignature(this, g);
    public string GetSZArrayType(string e) => e + "[]";
    public string GetArrayType(string e, ArrayShape s) => e + "[" + new string(',', s.Rank - 1) + "]";
    public string GetByReferenceType(string e) => e + "&";
    public string GetPointerType(string e) => e + "*";
    public string GetPinnedType(string e) => e + " pinned";
    public string GetGenericInstantiation(string g, System.Collections.Immutable.ImmutableArray<string> a) => g + "<" + string.Join(",", a) + ">";
    public string GetGenericTypeParameter(object? g, int i) => "!" + i;
    public string GetGenericMethodParameter(object? g, int i) => "!!" + i;
    public string GetFunctionPointerType(MethodSignature<string> s) => "fnptr";
    public string GetModifiedType(string m, string u, bool req) => u;
}
