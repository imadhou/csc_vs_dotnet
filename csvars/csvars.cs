#:package Microsoft.Diagnostics.Runtime@4.2.751201
#:property PublishAot=false
#:property Nullable=enable

// csvars - save the variables of a running C#/.NET program as "name = value".
//
//   dotnet run csvars.cs -- list                  show running .NET programs
//   dotnet run csvars.cs -- MyApp                 by name
//   dotnet run csvars.cs -- 1234                  or by PID
//   dotnet run csvars.cs -- 1234 --config         ASP.NET Core settings (builder.Configuration)
//   dotnet run csvars.cs -- 1234 --type Config    whole objects whose class name contains "Config"
//   dotnet run csvars.cs -- 1234 --find health    only lines containing "health"
//   dotnet run csvars.cs -- 1234 --out vars.txt   choose the output file
//   dotnet run csvars.cs -- 1234 --items 100      show more of each list (default 20)
//   dotnet run csvars.cs -- auto                  the only .NET program running (for Docker)
//   dotnet run csvars.cs -- 1234 --attach         Linux: pause and read directly, works across containers
//   dotnet run csvars.cs -- 1234 --all            include .NET's own objects (huge)
//
// Read-only: it copies the program's memory and reads the copy. With --attach
// there is no copy: the program is paused for a moment, then continues.
// Use it only on programs you are allowed to inspect. The output can contain
// private data such as passwords.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Diagnostics.Runtime;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

string? target = null, find = null, typeName = null, outPath = null;
bool all = false, config = false, attach = false;
int items = 20;
for (int i = 0; i < args.Length; i++)
{
    string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException();
    try
    {
        switch (args[i])
        {
            case "--find": find = Next(); break;
            case "--type": typeName = Next(); break;
            case "--out": outPath = Next(); break;
            case "--items": items = int.Parse(Next()); break;
            case "--attach": attach = true; break;
            case "--config": config = true; break;
            case "--all": all = true; break;
            default:
                if (args[i].StartsWith('-') || target is not (null or "auto")) throw new ArgumentException();
                target = args[i];
                break;
        }
    }
    catch (Exception e) when (e is ArgumentException or FormatException or OverflowException)
    {
        return Fail($"Problem with option: {args[i]}");
    }
}

if (target == null)
    return Fail("Usage: dotnet run csvars.cs -- list | auto | PID | NAME [--config] [--type CLASS] [--find TEXT] [--out FILE] [--items N] [--all] [--attach]");
if (attach && !OperatingSystem.IsLinux())
    return Fail("--attach is only for Linux and Docker containers. Leave it out here.");

if (target == "list")
{
    foreach (Process p in Process.GetProcesses().OrderBy(p => p.ProcessName, StringComparer.OrdinalIgnoreCase))
        if (p.Id != Environment.ProcessId && UsesDotNet(p))
            Console.WriteLine($"{p.Id,8}  {p.ProcessName}");
    return 0;
}

if (!int.TryParse(target, out int pid) && target == "auto")
{
    Process[] dotnet = Process.GetProcesses().Where(p => p.Id != Environment.ProcessId && UsesDotNet(p)).ToArray();
    if (dotnet.Length == 0)
        return Fail("No running .NET program was found. In Docker, check the pid and cap_add settings.");
    if (dotnet.Length > 1)
        return Fail("Several .NET programs are running. Use one of these PIDs: "
                    + string.Join(", ", dotnet.Select(p => $"{p.Id} ({p.ProcessName})")));
    pid = dotnet[0].Id;
}
else if (pid == 0)
{
    string name = target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? target[..^4] : target;
    Process[] matches = Process.GetProcessesByName(name);
    if (matches.Length == 0)
        return Fail($"No running program is called \"{name}\". Try: dotnet run csvars.cs -- list");
    if (matches.Length > 1)
        return Fail($"Several programs are called \"{name}\". Use one of these PIDs: "
                    + string.Join(", ", matches.Select(p => p.Id)));
    pid = matches[0].Id;
}

try
{
    using DataTarget data = attach
        ? DataTarget.AttachToProcess(pid, suspend: true)
        : DataTarget.CreateSnapshotAndAttach(pid);
    if (data.ClrVersions.Length == 0)
        return Fail("No .NET runtime found in that program. It may not be C#, or it may use "
                    + "Native AOT or Unity, which this tool can't read.");

    using ClrRuntime runtime = OpenRuntime(data.ClrVersions[0], pid);
    if (!runtime.Heap.CanWalkHeap)
        return Fail("The program was in the middle of a memory clean-up. Please try again.");

    string path = Path.GetFullPath(outPath ?? $"vars_{pid}_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
    var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
    if (!OperatingSystem.IsWindows())   // the file may hold secrets: owner only
        options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    Dumper dumper;
    using (var writer = new StreamWriter(path, Encoding.UTF8, options))
    {
        dumper = new Dumper(runtime, writer, find, typeName, items, all);
        if (config)
            dumper.Configuration();
        else
        {
            dumper.Statics();
            dumper.Objects();
            dumper.Related();
        }
    }
    if (typeName != null && !config)
        Console.WriteLine(dumper.Matches == 0
            ? $"No object with \"{typeName}\" in its class name was found. It may not be created yet."
            : $"{dumper.Matches} matching objects found.");
    if (config && dumper.Matches == 0)
        Console.WriteLine("No ASP.NET Core configuration was found in this program. Is it the right PID?");
    Console.WriteLine($"{dumper.Count} {(config ? "settings" : "variables")} saved to {path}");
    return 0;
}
catch (Exception e)
{
    return Fail($"Could not read that program: {e.Message}\n"
                + "Check that it is still running. If it runs as another user or as administrator, "
                + "start this tool as administrator (Windows) or with sudo (Linux).\n"
                + "On Windows, a 32-bit program can't be read by this 64-bit tool.");
}

static int Fail(string message)
{
    Console.Error.WriteLine(message);
    return 1;
}

/// ClrMD needs a helper library that matches the program's exact .NET version.
/// It is normally installed next to that .NET runtime. If it isn't there (single-file
/// programs), ClrMD tries to download it from Microsoft, which works on Windows only.
/// On Windows, ClrMD checks Microsoft's signature before loading it.
static ClrRuntime OpenRuntime(ClrInfo clr, int pid)
{
    string helper = clr.Flavor == ClrFlavor.Desktop ? "mscordacwks.dll"
        : OperatingSystem.IsWindows() ? "mscordaccore.dll"
        : OperatingSystem.IsMacOS() ? "libmscordaccore.dylib" : "libmscordaccore.so";
    string? folder = Path.GetDirectoryName(clr.ModuleInfo.FileName);
    string? path = folder == null ? null : Path.Combine(folder, helper);
    // A program in another container has its own files: Linux shows them here.
    string inContainer = $"/proc/{pid}/root{path}";
    if (OperatingSystem.IsLinux() && path != null && File.Exists(inContainer)) path = inContainer;
    return File.Exists(path) ? clr.CreateRuntime(path) : clr.CreateRuntime();
}

static bool UsesDotNet(Process p)
{
    try
    {
        foreach (ProcessModule m in p.Modules)
            if (m.ModuleName.ToLowerInvariant() is "coreclr.dll" or "clr.dll" or "libcoreclr.so" or "libcoreclr.dylib")
                return true;
    }
    catch { }   // no access, or it just closed
    return false;
}

class Dumper(ClrRuntime runtime, TextWriter output, string? find, string? typeName, int maxItems, bool all)
{
    readonly ClrHeap heap = runtime.Heap;
    readonly IDataReader memory = runtime.DataTarget.DataReader;
    readonly Dictionary<ulong, bool> frameworkModules = [];
    readonly Dictionary<ulong, Dictionary<string, object?>> enums = [];

    readonly HashSet<ulong> written = [];
    readonly Queue<ulong> related = [];

    public int Count { get; private set; }
    public int Matches { get; private set; }

    /// Which classes to list: with --type, those with that name (yours or .NET's);
    /// otherwise your own classes, or everything with --all.
    bool Wanted(ClrType type)
    {
        if (typeName == null) return all || !IsFramework(type.Module);
        string name = type.Name ?? "";
        int generic = name.IndexOf('<', Math.Min(1, name.Length));
        if (generic > 0) name = name[..generic];
        if (!typeName.Contains('.')) name = name[(name.LastIndexOf('.') + 1)..];
        return name.Contains(typeName, StringComparison.OrdinalIgnoreCase);
    }

    /// With --type: also list your own objects that the matching ones point to.
    public void Related()
    {
        if (typeName == null || related.Count == 0) return;
        output.WriteLine("\n===== OBJECTS THEY POINT TO =====");
        for (int n = 0; n < 500 && related.TryDequeue(out ulong id); n++)
            if (heap.GetObject(id).Type is { } type && !written.Contains(id))
                Members(type, id, interior: false, id);
    }

    // ---------------------------------------------------------- what to list

    /// Static variables: one per class, shared by the whole program.
    public void Statics()
    {
        output.WriteLine("===== STATIC VARIABLES =====\n");
        foreach (ClrModule module in runtime.EnumerateModules())
        {
            if (typeName == null && !all && IsFramework(module)) continue;
            ClrAppDomain domain = module.AppDomain;
            foreach ((ulong methodTable, _) in module.EnumerateTypeDefToMethodTableMap())
            {
                if (runtime.GetTypeByMethodTable(methodTable) is not { } type) continue;
                if (!Wanted(type)) continue;
                if (type.Name?.StartsWith("<PrivateImplementationDetails>") == true) continue;
                foreach (ClrStaticField field in type.StaticFields)
                {
                    if (CleanName(field.Name) is not { } name) continue;
                    string value = Try(() => StaticValue(field, domain));
                    Line($"{CleanType(type.Name)}.{name} = {value}");
                }
            }
        }
    }

    /// Objects: every "new Something()" that is still in memory.
    public void Objects()
    {
        output.WriteLine("\n===== OBJECTS =====");
        foreach (ClrObject obj in heap.EnumerateObjects())
        {
            if (obj.Type is not { } type || type.IsFree || type.IsArray || type.IsString) continue;
            if (!all && typeName == null && type.IsValueType) continue;   // already shown inside the object that uses it

            // An async method keeps its local variables in a "state machine".
            if (type.Name?.Contains("AsyncStateMachineBox<") == true
                && type.GetFieldByName("StateMachine") is { Type: { } machine } box)
            {
                if (machine.IsValueType && Wanted(machine))
                    Members(machine, box.GetAddress(obj.Address), interior: true, obj.Address);
                continue;
            }
            if (!Wanted(type)) continue;
            Matches++;
            Members(type, obj.Address, interior: false, obj.Address);
        }
    }

    void Members(ClrType type, ulong address, bool interior, ulong id)
    {
        written.Add(id);
        var lines = new List<string>();
        foreach (ClrInstanceField field in type.Fields)
        {
            // Skip variables inherited from .NET classes (a window has hundreds).
            if (!all && typeName == null && IsFramework(field.ContainingType.Module)) continue;
            if (CleanName(field.Name) is not { } name) continue;
            string value = Try(() => Value(field.ElementType, field.Type, field.GetAddress(address, interior), 0));
            lines.Add($"    {name} = {value}");
        }
        if (find != null)
            lines.RemoveAll(l => !l.Contains(find, StringComparison.OrdinalIgnoreCase));
        if (lines.Count == 0) return;
        output.WriteLine($"\n{CleanType(type.Name)}@{id:x}");
        foreach (string line in lines) output.WriteLine(line);
        Count += lines.Count;
    }

    void Line(string line)
    {
        if (find != null && !line.Contains(find, StringComparison.OrdinalIgnoreCase)) return;
        output.WriteLine(line);
        Count++;
    }

    // ------------------------------------------- ASP.NET Core configuration

    /// builder.Configuration is a list of sources (appsettings.json, environment
    /// variables, command line...). When a key is in several, the last one wins.
    public void Configuration()
    {
        const string ns = "Microsoft.Extensions.Configuration.";
        var found = new List<(ClrObject Root, SortedDictionary<string, (string Value, string Source)> Settings)>();
        var nested = new HashSet<ulong>();
        foreach (ClrObject obj in heap.EnumerateObjects())
        {
            if (obj.Type?.Name is not (ns + "ConfigurationManager" or ns + "ConfigurationRoot")) continue;
            var settings = new SortedDictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase);
            ReadSources(obj, settings, nested, 0);
            if (settings.Count > 0) found.Add((obj, settings));
        }
        foreach (var (root, settings) in found.Where(f => !nested.Contains(f.Root.Address))
                                              .OrderByDescending(f => f.Settings.Count))
        {
            Matches++;
            output.WriteLine($"===== {CleanType(root.Type!.Name)}@{root.Address:x} =====\n");
            foreach (var (key, (value, source)) in settings)
                Line($"{key} = {value}   ({source})");
            output.WriteLine();
        }
    }

    void ReadSources(ClrObject root, SortedDictionary<string, (string, string)> settings, HashSet<ulong> nested, int depth)
    {
        ClrObject holder = root;
        foreach (string step in (string[])["_providerManager", "_refCountedProviders"])
            if (Member(holder, step) is { IsNull: false } inner) holder = inner;

        foreach (ClrObject provider in ListItems(Member(holder, "_providers", "<Providers>k__BackingField")))
        {
            // One configuration can contain another one.
            if (Member(provider, "_config") is { IsNull: false } child)
            {
                nested.Add(child.Address);
                if (depth < 5) ReadSources(child, settings, nested, depth + 1);
                continue;
            }
            string source = (provider.Type?.Name ?? "?").Split('.')[^1].Replace("ConfigurationProvider", "");
            ClrObject file = Member(Member(provider, "<Source>k__BackingField"), "<Path>k__BackingField");
            if (file.Type?.IsString == true) source = file.AsString() ?? source;
            foreach (var (key, value) in Pairs(Member(provider, "<Data>k__BackingField")))
                settings[key] = (value, source);
        }
    }

    ClrObject Member(ClrObject obj, params string[] names) =>
        obj.Type is { } type && Field(type, names) is { IsObjectReference: true } field ? Follow(obj, field) : default;

    IEnumerable<ClrObject> ListItems(ClrObject list)
    {
        ClrObject array = Member(list, "_items");
        if (array.Type == null) yield break;
        int size = Read<int>(list.Type!.GetFieldByName("_size")!.GetAddress(list.Address));
        for (int i = 0; i < size; i++)
            yield return heap.GetObject(Pointer(array.Type.GetArrayElementAddress(array.Address, i)));
    }

    /// All entries of a Dictionary<string, string>.
    IEnumerable<(string Key, string Value)> Pairs(ClrObject dictionary)
    {
        ClrObject entries = Member(dictionary, "_entries");
        if (entries.Type is not { ComponentType: { } entry } array) yield break;
        int used = Read<int>(dictionary.Type!.GetFieldByName("_count")!.GetAddress(dictionary.Address));
        ClrInstanceField key = Field(entry, "key")!, value = Field(entry, "value")!, next = Field(entry, "next")!;
        for (int i = 0; i < used; i++)
        {
            ulong at = array.GetArrayElementAddress(entries.Address, i);
            if (Read<int>(next.GetAddress(at, true)) < -1) continue;   // removed entry
            ulong k = Pointer(key.GetAddress(at, true)), v = Pointer(value.GetAddress(at, true));
            if (k != 0) yield return (heap.GetObject(k).AsString(4096) ?? "?", v == 0 ? "null" : Text(heap.GetObject(v)));
        }
    }

    // ------------------------------------------------------- memory -> value

    string StaticValue(ClrStaticField field, ClrAppDomain domain)
    {
        if (!field.IsInitialized(domain)) return "(not created yet)";
        if (field.ElementType == ClrElementType.Struct)
        {
            ClrValueType s = field.ReadStruct(domain);
            return s.Type == null ? "(unreadable)" : Struct(s.Type, s.Type.Name, s.Address, 0);
        }
        return Value(field.ElementType, field.Type, field.GetAddress(domain), 0);
    }

    string Value(ClrElementType kind, ClrType? type, ulong at, int depth)
    {
        if (type?.IsEnum == true) return EnumName(type, at);
        switch (kind)
        {
            case ClrElementType.Boolean: return Read<byte>(at) != 0 ? "true" : "false";
            case ClrElementType.Char: return $"'{Escape(((char)Read<ushort>(at)).ToString())}'";
            case ClrElementType.Int8: return Read<sbyte>(at).ToString();
            case ClrElementType.UInt8: return Read<byte>(at).ToString();
            case ClrElementType.Int16: return Read<short>(at).ToString();
            case ClrElementType.UInt16: return Read<ushort>(at).ToString();
            case ClrElementType.Int32: return Read<int>(at).ToString();
            case ClrElementType.UInt32: return Read<uint>(at).ToString();
            case ClrElementType.Int64: return Read<long>(at).ToString();
            case ClrElementType.UInt64: return Read<ulong>(at).ToString();
            case ClrElementType.Float: return Read<float>(at).ToString();
            case ClrElementType.Double: return Read<double>(at).ToString();
            case ClrElementType.NativeInt:
            case ClrElementType.NativeUInt:
            case ClrElementType.Pointer:
            case ClrElementType.FunctionPointer: return $"0x{Pointer(at):x}";
            case ClrElementType.Struct: return Struct(type, type?.Name, at, depth);
            case ClrElementType.String:
            case ClrElementType.Class:
            case ClrElementType.Object:
            case ClrElementType.SZArray:
            case ClrElementType.Array:
                ulong target = Pointer(at);
                return target == 0 ? "null" : Object(heap.GetObject(target), depth);
            default: return "(unknown type)";
        }
    }

    string Struct(ClrType? type, string? name, ulong at, int depth)
    {
        switch (name)
        {
            case "System.Decimal": return Read<decimal>(at).ToString();
            case "System.DateTime": return Read<DateTime>(at).ToString("yyyy-MM-dd HH:mm:ss.fff");
            case "System.TimeSpan": return Read<TimeSpan>(at).ToString();
            case "System.DateOnly": return Read<DateOnly>(at).ToString("yyyy-MM-dd");
            case "System.TimeOnly": return Read<TimeOnly>(at).ToString("HH:mm:ss.fff");
            case "System.Guid": return Read<Guid>(at).ToString();
        }
        if (type == null) return "(unknown struct)";

        // int? and friends: a "has a value" flag followed by the value.
        if (name!.StartsWith("System.Nullable<") && type.GetFieldByName("hasValue") is { } has
            && type.GetFieldByName("value") is { } inner)
        {
            if (Read<byte>(has.GetAddress(at, true)) == 0) return "null";
            ulong innerAt = inner.GetAddress(at, true);
            return inner.ElementType == ClrElementType.Struct
                ? Struct(inner.Type, name["System.Nullable<".Length..^1], innerAt, depth)
                : Value(inner.ElementType, inner.Type, innerAt, depth);
        }
        if (depth >= 4) return "{...}";
        return "{ " + string.Join(", ", type.Fields.Select(f =>
            $"{CleanName(f.Name) ?? f.Name} = {Value(f.ElementType, f.Type, f.GetAddress(at, true), depth + 1)}")) + " }";
    }

    string Object(ClrObject obj, int depth)
    {
        if (obj.Type is not { } type) return "(unreadable)";
        string name = type.Name ?? "?";
        if (type.IsString) return Text(obj);
        if (type.IsValueType)   // a value stored in an "object" variable
            return Value(type.IsPrimitive ? type.ElementType : ClrElementType.Struct, type,
                         obj.Address + (ulong)memory.PointerSize, depth);

        string reference = $"{CleanType(name)}@{obj.Address:x}";
        if (typeName != null && !type.IsArray && !IsFramework(type.Module) && !written.Contains(obj.Address))
            related.Enqueue(obj.Address);
        if (depth >= 3) return reference;

        if (type.IsArray)
            return Sequence(obj, 0, obj.AsArray().Length, depth);

        if (name.StartsWith("System.Collections.Generic.List<"))
            return Field(type, "_items") is { } list && Field(type, "_size") is { } size
                ? Sequence(Follow(obj, list), 0, Read<int>(size.GetAddress(obj.Address)), depth)
                : reference;

        bool isSet = name.StartsWith("System.Collections.Generic.HashSet<");
        if (isSet || name.StartsWith("System.Collections.Generic.Dictionary<"))
            return Table(obj, type, isSet, depth) ?? reference;

        return reference;
    }

    string Sequence(ClrObject array, int start, int length, int depth)
    {
        if (array.Type is not { ComponentType: var element } type) return "[0] { }";
        ClrElementType kind = element?.ElementType ?? ClrElementType.Object;
        int shown = Math.Min(length, maxItems);
        var parts = new List<string>();
        for (int i = start; i < start + shown; i++)
            parts.Add(Try(() => Value(kind, element, type.GetArrayElementAddress(array.Address, i), depth + 1)));
        return Wrap(parts, length);
    }

    /// Dictionary and HashSet keep their content in an "entries" array.
    string? Table(ClrObject obj, ClrType type, bool isSet, int depth)
    {
        if (Field(type, "_entries", "entries", "_slots", "m_slots") is not { } entriesField) return null;
        if (Field(type, "_count", "count", "_lastIndex", "m_lastIndex") is not { } countField) return null;
        ClrObject entries = Follow(obj, entriesField);
        if (entries.Type is not { ComponentType: { } entry } arrayType) return "[0] { }";

        ClrInstanceField? key = Field(entry, "key"), value = Field(entry, "value", "Value");
        ClrInstanceField? next = Field(entry, "next", "Next");
        if (value == null || next == null || (!isSet && key == null)) return null;

        // Modern .NET marks removed entries with next < -1, .NET Framework with hashCode < 0.
        bool modern = type.GetFieldByName("_entries") != null;
        ClrInstanceField? hash = Field(entry, "hashCode");
        int used = Math.Min(Read<int>(countField.GetAddress(obj.Address)), entries.AsArray().Length);
        int total = 0;
        var parts = new List<string>();
        for (int i = 0; i < used; i++)
        {
            ulong at = arrayType.GetArrayElementAddress(entries.Address, i);
            bool removed = modern ? Read<int>(next.GetAddress(at, true)) < -1
                                  : hash != null && Read<int>(hash.GetAddress(at, true)) < 0;
            if (removed) continue;
            if (++total > maxItems) continue;
            string Part(ClrInstanceField f) =>
                Try(() => Value(f.ElementType, f.Type, f.GetAddress(at, true), depth + 1));
            parts.Add(isSet ? Part(value) : $"{Part(key!)}: {Part(value)}");
        }
        return Wrap(parts, total);
    }

    string EnumName(ClrType type, ulong at)
    {
        int size = type.Fields.FirstOrDefault()?.Size ?? 4;
        ulong bits = size switch { 1 => Read<byte>(at), 2 => Read<ushort>(at), 8 => Read<ulong>(at), _ => Read<uint>(at) };
        if (!enums.TryGetValue(type.MethodTable, out var names))
        {
            names = [];
            foreach ((string n, object? v) in type.AsEnum().EnumerateValues()) names[n] = v;
            enums[type.MethodTable] = names;
        }
        ulong mask = size >= 8 ? ulong.MaxValue : (1UL << (size * 8)) - 1;
        var values = names.Where(p => p.Value != null)
                          .Select(p => (p.Key, Bits: (ulong)(Int128)Convert.ToDecimal(p.Value) & mask)).ToList();
        foreach (var (n, v) in values) if (v == bits) return n;
        var flags = values.Where(p => p.Bits != 0 && (bits & p.Bits) == p.Bits).ToList();
        return flags.Count > 0 && flags.Aggregate(0UL, (a, f) => a | f.Bits) == bits
            ? string.Join(" | ", flags.Select(f => f.Key)) : bits.ToString();
    }

    // --------------------------------------------------------------- helpers

    T Read<T>(ulong at) where T : unmanaged =>
        memory.Read(at, out T value) ? value : throw new IOException();

    ulong Pointer(ulong at) => memory.ReadPointer(at, out ulong value) ? value : throw new IOException();

    ClrObject Follow(ClrObject obj, ClrInstanceField field)
    {
        ulong target = Pointer(field.GetAddress(obj.Address));
        return target == 0 ? default : heap.GetObject(target);
    }

    static ClrInstanceField? Field(ClrType type, params string[] names) =>
        names.Select(type.GetFieldByName).FirstOrDefault(f => f != null);

    static string Try(Func<string> read)
    {
        try { return read(); }
        catch (Exception) { return "(unreadable)"; }   // one bad value must not stop the rest
    }

    static string Wrap(List<string> parts, int total) => total == 0 ? "[0] { }" :
        $"[{total}] {{ {string.Join(", ", parts)}{(total > parts.Count ? ", ..." : "")} }}";

    static string Text(ClrObject obj)
    {
        string text = obj.AsString(2001) ?? "";
        return text.Length > 2000 ? $"\"{Escape(text[..2000])}\"..." : $"\"{Escape(text)}\"";
    }

    static string Escape(string text)
    {
        var sb = new StringBuilder();
        foreach (char c in text)
            sb.Append(c switch
            {
                '\\' => "\\\\", '"' => "\\\"", '\n' => "\\n", '\r' => "\\r", '\t' => "\\t",
                _ when char.IsControl(c) || char.IsSurrogate(c) && text.Length == 1 => $"\\u{(int)c:x4}",
                _ => c.ToString()
            });
        return sb.ToString();
    }

    /// The compiler renames some variables: "<Health>k__BackingField" is the
    /// property Health, "<total>5__2" is the local variable total.
    string? CleanName(string? name)
    {
        if (name == null) return all ? "(no name)" : null;
        if (name == "<>4__this") return "this";
        if (name.StartsWith("<>")) return all ? name : null;   // compiler bookkeeping
        int end = name.IndexOf('>');
        return name.StartsWith('<') && end > 1 ? name[1..end] : name;
    }

    static string CleanType(string? name) =>
        (name ?? "?").Replace("System.Collections.Generic.", "").Replace("System.Private.CoreLib.", "");

    bool IsFramework(ClrModule? module)
    {
        if (module == null) return true;
        if (frameworkModules.TryGetValue(module.Address, out bool known)) return known;
        string path = (module.Name ?? module.AssemblyName ?? "").Replace('\\', '/');
        string file = path[(path.LastIndexOf('/') + 1)..];
        string[] prefixes = ["System.", "Microsoft.", "mscorlib", "netstandard", "WindowsBase", "Presentation",
                             "UIAutomation", "WindowsFormsIntegration", "DirectWriteForwarder", "Accessibility"];
        bool result = file.Equals("System", StringComparison.OrdinalIgnoreCase)
            || prefixes.Any(p => file.StartsWith(p, StringComparison.OrdinalIgnoreCase))
            || path.Contains("/shared/Microsoft.", StringComparison.OrdinalIgnoreCase)
            || path.Contains("/Microsoft.NET/", StringComparison.OrdinalIgnoreCase);
        return frameworkModules[module.Address] = result;
    }
}