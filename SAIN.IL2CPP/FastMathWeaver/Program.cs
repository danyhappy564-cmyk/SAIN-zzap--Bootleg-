// Build step: points SAIN.dll's calls to simple Unity math (Vector3 - Vector3, Mathf.Max, Object ==, ...) at SAIN.Helpers.FastMath.
//
// Under IL2CPP even those are calls into the game, and every value that comes back is boxed on the game's garbage collected
// heap. Measured on Streets with 16 people: 242,000 small objects and 5.4 MB per second, a collection (a 40-70 ms hitch)
// every 25-60 s. FastMath has the same formulas in plain C#.
//
//   FastMathWeaver <SAIN.dll> <file with the reference folders, one per line>    rewrite in place
//   FastMathWeaver --list <SAIN.dll>    only list the UnityEngine math calls that are left
using Mono.Cecil;
using Mono.Cecil.Cil;

const string Fast = "SAIN.Helpers.FastMath";
string[] owners = ["UnityEngine.Vector3", "UnityEngine.Vector2", "UnityEngine.Mathf", "UnityEngine.Quaternion", "UnityEngine.Object", "UnityEngine.Color", "UnityEngine.Time", "UnityEngine.RaycastHit"];
// NativeArray<T>: only for T without references, whose C# layout is the same as the game's (checked in the game)
const string NativeArrayType = "Unity.Collections.NativeArray`1";
string[] elements = ["UnityEngine.RaycastHit", "UnityEngine.RaycastCommand", "UnityEngine.Vector3", "System.Single"];

bool list = args[0] == "--list";
string path = args[list ? 1 : 0];
using var stream = new MemoryStream(File.ReadAllBytes(path));
var resolver = new DefaultAssemblyResolver();
if (!list)
{
    foreach (var folder in File.ReadAllLines(args[1]).Where(Directory.Exists))
    {
        resolver.AddSearchDirectory(folder);
    }
}
var assembly = AssemblyDefinition.ReadAssembly(stream, new ReaderParameters { ReadSymbols = false, AssemblyResolver = resolver });
var module = assembly.MainModule;

// FastMath method name: <Type>_<method>, the instance as the first parameter (by reference for a struct)
var fast = module.GetType(Fast);
if (fast == null && !list)
{
    Console.Error.WriteLine($"{Fast} not found in {path}");
    return 1;
}
string Key(string name, IEnumerable<string> parameters) => name + "(" + string.Join(",", parameters) + ")";
var replacements = (fast?.Methods.ToArray() ?? []).Where(m => m.IsStatic && m.IsPublic && !m.HasGenericParameters && m.Name.Contains('_')).ToDictionary(m => Key(m.Name, m.Parameters.Select(p => p.ParameterType.FullName)));

int changed = 0;
var used = new HashSet<string>();
var left = new Dictionary<string, int>();
foreach (var type in module.GetTypes())
{
    if (type.FullName == Fast)
    {
        continue;
    }
    foreach (var method in type.Methods.Where(m => m.HasBody))
    {
        foreach (var instruction in method.Body.Instructions)
        {
            if (instruction.Operand is MethodReference onArray && onArray.DeclaringType is GenericInstanceType array && array.ElementType.FullName == NativeArrayType && elements.Contains(array.GenericArguments[0].FullName))
            {
                var generic = fast?.Methods.FirstOrDefault(m => m.HasGenericParameters && m.Name == "NativeArray_" + onArray.Name);
                if (generic != null && (instruction.OpCode == OpCodes.Call || instruction.OpCode == OpCodes.Callvirt))
                {
                    var closed = new GenericInstanceMethod(generic);
                    closed.GenericArguments.Add(array.GenericArguments[0]);
                    used.Add(onArray.Name + " " + array.GenericArguments[0].Name);
                    changed++;
                    if (!list)
                    {
                        instruction.OpCode = OpCodes.Call;
                        instruction.Operand = closed;
                    }
                }
                continue;
            }
            if (instruction.Operand is not MethodReference call || !owners.Contains(call.DeclaringType.FullName))
            {
                continue;
            }
            bool isNew = instruction.OpCode == OpCodes.Newobj;
            if (!isNew && instruction.OpCode != OpCodes.Call && instruction.OpCode != OpCodes.Callvirt)
            {
                continue;
            }
            var parameters = call.Parameters.Select(p => p.ParameterType.FullName);
            // new Vector3(x, y, z) as a value: Vector3_new(x, y, z). On a local: call .ctor on its address: Vector3_ctor(ref v, x, y, z)
            string name = call.DeclaringType.Name + "_" + (call.Name == ".ctor" ? (isNew ? "new" : "ctor") : call.Name);
            if (call.HasThis && !isNew)
            {
                parameters = parameters.Prepend(call.DeclaringType.FullName + (call.DeclaringType.IsValueType ? "&" : ""));
            }
            string key = Key(name, parameters);
            if (replacements.TryGetValue(key, out var replacement))
            {
                if (replacement.ReturnType.FullName != (isNew ? call.DeclaringType.FullName : call.ReturnType.FullName))
                {
                    Console.Error.WriteLine($"{key}: returns {replacement.ReturnType.FullName}, the original {call.ReturnType.FullName}");
                    return 1;
                }
                used.Add(key);
                changed++;
                if (!list)
                {
                    instruction.OpCode = OpCodes.Call;
                    instruction.Operand = replacement;
                }
            }
            else
            {
                left[key] = left.GetValueOrDefault(key) + 1;
            }
        }
    }
}

if (list)
{
    foreach (var x in left.OrderByDescending(x => x.Value))
    {
        Console.WriteLine($"{x.Value,5} {x.Key}");
    }
    Console.WriteLine($"replaceable now: {changed}");
    return 0;
}
if (changed > 0)
{
    using var result = new MemoryStream();
    assembly.Write(result);
    File.WriteAllBytes(path, result.ToArray());
}
Console.WriteLine($"FastMath: {changed} calls in {used.Count} kinds now stay in C#, {left.Values.Sum()} still go into the game");
return 0;
