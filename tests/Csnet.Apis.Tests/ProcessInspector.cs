using System.Diagnostics;
using System.Text;
using Microsoft.Diagnostics.Runtime;

namespace Csvars;

/// The features of csvars.cs as a class, so another program can call them.
/// Package needed: Microsoft.Diagnostics.Runtime 4.2.751201.
public class ProcessInspector
{
    /// Prints the running .NET programs (PID and name), like "csvars list".
    /// Only programs this user can open are shown: Windows hides the modules of the others.
    public void List()
    {
        var found = DotNetProcesses();
        if (found.Count == 0)
        {
            Console.WriteLine("No running .NET program was found.");
            return;
        }
        Console.WriteLine($"{"PID",8}  NAME");
        foreach (var (pid, name) in found)
            Console.WriteLine($"{pid,8}  {name}");
    }

    /// For each running .NET program, prints all the text in its memory, with no
    /// addresses or class names:
    /// 1. its ASP.NET Core settings (builder.Configuration), with their source;
    /// 2. the text held by static variables and objects, as "field = text", one group per object;
    /// 3. the text no field holds.
    /// Programs are read one after another. Windows: from a snapshot, the program keeps running.
    /// Linux: the program is paused while it is read, and released before anything is printed.
    /// The output holds passwords and keys in plain text.
    public void Config()
    {
        int count = 0;
        foreach (Process p in Process.GetProcesses())
        {
            int pid; string name;
            using (p)
            {
                if (p.Id == Environment.ProcessId || p.ProcessName != "dotnet") continue;
                pid = p.Id; name = p.ProcessName;
            }
            count++;
            Console.WriteLine($"########## {name} (PID {pid}) ##########");
            try
            {
                foreach (string line in ReadText(pid))
                    Console.WriteLine(line);
                return;
            }
            catch (Exception e)   // one program that can't be read must not stop the others
            {
                Console.WriteLine($"Could not read it: {e.Message}");
            }
            Console.WriteLine();
        }
        if (count == 0)
            Console.WriteLine("No running .NET program was found.");
    }

    /// For the first two .NET programs: how much RAM they use, then their RAM as text,
    /// like "csvars PID": static variables and objects, as "name = value".
    public void Ram()
    {
        int shown = 0;
        foreach (Process p in Process.GetProcesses())
        {
            using (p)
            {
                if (p.Id == Environment.ProcessId || !UsesDotNet(p)) continue;
                try
                {
                    Console.WriteLine($"########## {p.ProcessName} (PID {p.Id}) ##########");
                    Console.WriteLine($"RAM used (working set) = {Mb(p.WorkingSet64)}");
                    Console.WriteLine($"Private memory         = {Mb(p.PrivateMemorySize64)}");
                    Console.WriteLine($"Peak RAM               = {Mb(p.PeakWorkingSet64)}");
                    Console.WriteLine();

                    using DataTarget data = Open(p.Id);
                    if (data.ClrVersions.Length == 0)
                        throw new InvalidOperationException("no .NET runtime in it (Native AOT or Unity?).");
                    using ClrRuntime runtime = OpenRuntime(data.ClrVersions[0], p.Id);
                    if (!runtime.Heap.CanWalkHeap)
                        throw new InvalidOperationException("it was in the middle of a memory clean-up. Try again.");
                    // Only objects created with "new", and only their text values.
                    var dumper = new Dumper(runtime, find: null, typeName: null, maxItems: 20, all: false, textOnly: true);
                    dumper.Objects();
                    Console.WriteLine();
                    Console.WriteLine($"{dumper.Count} variables");
                }
                catch (Exception e)   // it may have just closed
                {
                    Console.WriteLine($"Could not read it: {e.Message}");
                }
                Console.WriteLine();
            }
            if (++shown == 2) break;
        }
        if (shown == 0)
            Console.WriteLine("No running .NET program was found.");
    }

    static string Mb(long bytes) => $"{bytes / 1024.0 / 1024.0:F1} MB";

    // ------------------------------------------------------------ processes

    /// The .NET programs that are running, without this one, sorted by name.
    static List<(int Pid, string Name)> DotNetProcesses()
    {
        var found = new List<(int, string)>();
        foreach (Process p in Process.GetProcesses())
            using (p)
                if (p.Id != Environment.ProcessId && UsesDotNet(p))
                    found.Add((p.Id, p.ProcessName));
        return found.OrderBy(p => p.Item2, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Item1).ToList();
    }

    /// A .NET program has the .NET runtime (coreclr, or clr for .NET Framework) loaded.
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

    // -------------------------------------------------------- configuration

    /// All the text of one program, as the lines Config() prints. Everything is read
    /// before returning, so the program is released (Linux) before printing starts.
    static List<string> ReadText(int pid)
    {
        using DataTarget data = Open(pid);
        if (data.ClrVersions.Length == 0)
            throw new InvalidOperationException("no .NET runtime in it (Native AOT or Unity?).");
        using ClrRuntime runtime = OpenRuntime(data.ClrVersions[0], pid);
        if (!runtime.Heap.CanWalkHeap)
            throw new InvalidOperationException("it was in the middle of a memory clean-up. Try again.");

        var lines = new List<string> { "===== SETTINGS =====" };
        var configurations = new ConfigReader(runtime).Read();
        if (configurations.Count == 0)
            lines.Add("(no ASP.NET Core configuration found)");
        foreach (var settings in configurations)
        {
            foreach (var (key, (value, source)) in settings)
                lines.Add($"{key} = {value}   ({source})");
            lines.Add("");
        }
        new TextCollector(runtime).Read(lines);
        return lines;
    }

    /// Opens a program's memory without writing any file.
    /// Windows: a snapshot kept in memory, the program keeps running.
    /// Linux: a snapshot would be a dump file written by createdump in /tmp, so read the
    /// program directly instead (ptrace). It is paused while being read.
    static DataTarget Open(int pid) => OperatingSystem.IsWindows()
        ? DataTarget.CreateSnapshotAndAttach(pid)
        : DataTarget.AttachToProcess(pid, suspend: true);

    /// ClrMD needs the helper library (DAC) of the program's exact .NET version.
    /// It sits next to that program's runtime, so it matches by construction.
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
        // ClrMD may read the runtime's version as 0.0 (seen with Docker Desktop): skip that check.
        // No fallback to clr.CreateRuntime(): it would download the helper and save it to a cache folder.
        return File.Exists(path) ? clr.CreateRuntime(path, ignoreMismatch: true)
            : throw new FileNotFoundException($"{helper} was not found next to the program's .NET runtime.");
    }

    /// Reads builder.Configuration: ConfigurationManager > _providerManager > _refCountedProviders
    /// > _providers (or ConfigurationRoot > _providers), then each provider's Data.
    /// When a key is in several providers, the last one wins.
    sealed class ConfigReader(ClrRuntime runtime)
    {
        const string Ns = "Microsoft.Extensions.Configuration.";
        readonly ClrHeap heap = runtime.Heap;
        readonly IDataReader memory = runtime.DataTarget.DataReader;

        /// The configurations found, biggest first. Chained ones (a configuration
        /// inside another) are merged into the one that holds them.
        public List<SortedDictionary<string, (string Value, string Source)>> Read()
        {
            var found = new List<(ClrObject Root, SortedDictionary<string, (string, string)> Settings)>();
            var nested = new HashSet<ulong>();
            foreach (ClrObject obj in heap.EnumerateObjects())
            {
                if (obj.Type?.Name is not (Ns + "ConfigurationManager" or Ns + "ConfigurationRoot")) continue;
                var settings = new SortedDictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase);
                ReadSources(obj, settings, nested, 0);
                if (settings.Count > 0) found.Add((obj, settings));
            }
            return found.Where(f => !nested.Contains(f.Root.Address))
                        .OrderByDescending(f => f.Settings.Count)
                        .Select(f => f.Settings)
                        .ToList();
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

        /// The items of a List<T>.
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

        /// A string in quotes; text over 2,000 characters is cut.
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
                    '\\' => "\\\\",
                    '"' => "\\\"",
                    '\n' => "\\n",
                    '\r' => "\\r",
                    '\t' => "\\t",
                    _ when char.IsControl(c) || char.IsSurrogate(c) && text.Length == 1 => $"\\u{(int)c:x4}",
                    _ => c.ToString()
                });
            return sb.ToString();
        }
    }

    // ------------------------------------------------------- all text in RAM

    /// Every string of the program. A string held by a field is shown as "field = text",
    /// following structs and arrays ("Address.City", "_items[2]"), one group per object.
    /// Strings that no field holds come last. No addresses, no class names.
    sealed class TextCollector(ClrRuntime runtime)
    {
        const int MaxElements = 100;   // per array: the rest still comes out, in OTHER TEXT
        const int MaxDepth = 3;        // structs inside structs
        readonly ClrHeap heap = runtime.Heap;
        readonly IDataReader memory = runtime.DataTarget.DataReader;
        readonly HashSet<ulong> named = [];   // strings already shown with a field name

        public void Read(List<string> output)
        {
            var shown = new HashSet<string>();   // groups already shown: identical objects are skipped
            var lines = new List<string>();

            void Flush()
            {
                if (lines.Count > 0 && shown.Add(string.Join("\n", lines)))
                {
                    output.AddRange(lines);
                    output.Add("");
                }
                lines.Clear();
            }

            output.Add("===== TEXT IN STATIC VARIABLES =====");
            foreach (ClrModule module in runtime.EnumerateModules())
                foreach ((ulong methodTable, _) in module.EnumerateTypeDefToMethodTableMap())
                {
                    if (runtime.GetTypeByMethodTable(methodTable) is not { } type) continue;
                    foreach (ClrStaticField field in type.StaticFields)
                        Try(() =>
                        {
                            if (field.ElementType is ClrElementType.Struct || !field.IsInitialized(module.AppDomain)) return;
                            Value(field.ElementType, field.Type, field.GetAddress(module.AppDomain), CleanName(field.Name), lines, 0);
                        });
                    Flush();
                }

            output.Add("===== TEXT IN OBJECTS =====");
            foreach (ClrObject obj in heap.EnumerateObjects())
            {
                if (obj.Type is not { } type || type.IsFree || type.IsString || type.IsArray) continue;
                Try(() => ObjectText(obj, type, lines));
                Flush();
            }

            output.Add("===== OTHER TEXT =====");
            foreach (ClrObject obj in heap.EnumerateObjects())
                if (obj.Type?.IsString == true && !named.Contains(obj.Address) && Text(obj) is { } text)
                    output.Add(text);
        }

        void ObjectText(ClrObject obj, ClrType type, List<string> lines)
        {
            string name = type.Name ?? "";
            if (name.StartsWith("System.Collections.Generic.List<")
                && type.GetFieldByName("_items") is { } items && type.GetFieldByName("_size") is { } size)
            {
                ulong array = Pointer(items.GetAddress(obj.Address));
                if (array != 0) ArrayText(heap.GetObject(array), "", lines, 0, Read<int>(size.GetAddress(obj.Address)));
                return;
            }
            if (name.StartsWith("System.Collections.Generic.Dictionary<") && DictionaryText(obj, type, lines))
                return;
            Fields(type, obj.Address, interior: false, "", lines, 0);
        }

        void Fields(ClrType type, ulong address, bool interior, string path, List<string> lines, int depth)
        {
            foreach (ClrInstanceField field in type.Fields)
            {
                string name = CleanName(field.Name);
                Value(field.ElementType, field.Type, field.GetAddress(address, interior),
                      path.Length == 0 ? name : $"{path}.{name}", lines, depth);
            }
        }

        /// One variable: text is shown, structs and arrays are followed,
        /// other objects are skipped (they get their own group).
        void Value(ClrElementType kind, ClrType? type, ulong at, string path, List<string> lines, int depth)
        {
            switch (kind)
            {
                case ClrElementType.String:
                case ClrElementType.Class:
                case ClrElementType.Object:   // an "object" variable may hold a string
                    ulong target = Pointer(at);
                    if (target != 0 && heap.GetObject(target) is { Type.IsString: true } text) Add(path, text, lines);
                    break;
                case ClrElementType.SZArray:
                    target = Pointer(at);
                    if (target != 0) ArrayText(heap.GetObject(target), path, lines, depth, int.MaxValue);
                    break;
                case ClrElementType.Struct:
                    if (depth < MaxDepth && type != null) Fields(type, at, interior: true, path, lines, depth + 1);
                    break;
            }
        }

        void ArrayText(ClrObject array, string path, List<string> lines, int depth, int count)
        {
            if (array.Type is not { ComponentType: { } element } type || depth >= MaxDepth) return;
            int length = Math.Min(Math.Min(array.AsArray().Length, count), MaxElements);
            ClrElementType kind = element.IsString ? ClrElementType.String : element.ElementType;
            if (kind is not (ClrElementType.String or ClrElementType.Class or ClrElementType.Object or ClrElementType.Struct))
                return;   // numbers, bytes...: not text
            for (int i = 0; i < length; i++)
                Value(kind, element, type.GetArrayElementAddress(array.Address, i), $"{path}[{i}]", lines, depth + 1);
        }

        /// Dictionary with text keys: ["key"] = value. Returns false for other keys.
        bool DictionaryText(ClrObject dictionary, ClrType type, List<string> lines)
        {
            if (type.GetFieldByName("_entries") is not { } entriesField || type.GetFieldByName("_count") is not { } countField)
                return false;
            ulong entriesAt = Pointer(entriesField.GetAddress(dictionary.Address));
            if (entriesAt == 0) return true;
            ClrObject entries = heap.GetObject(entriesAt);
            if (entries.Type is not { ComponentType: { } entry } array
                || entry.GetFieldByName("key") is not { ElementType: ClrElementType.String } key
                || entry.GetFieldByName("value") is not { } value || entry.GetFieldByName("next") is not { } next)
                return false;
            int used = Math.Min(Math.Min(Read<int>(countField.GetAddress(dictionary.Address)), entries.AsArray().Length), MaxElements);
            for (int i = 0; i < used; i++)
            {
                ulong at = array.GetArrayElementAddress(entries.Address, i);
                if (Read<int>(next.GetAddress(at, true)) < -1) continue;   // removed entry
                ulong k = Pointer(key.GetAddress(at, true));
                if (k == 0) continue;
                ClrObject keyText = heap.GetObject(k);
                named.Add(k);
                Value(value.ElementType, value.Type, value.GetAddress(at, true), $"[{Text(keyText) ?? "\"\""}]", lines, 1);
            }
            return true;
        }

        void Add(string path, ClrObject text, List<string> lines)
        {
            named.Add(text.Address);
            if (Text(text) is { } value) lines.Add($"{path} = {value}");
        }

        /// "<Name>k__BackingField" is the property Name.
        static string CleanName(string? name)
        {
            if (name == null) return "?";
            if (name == "<>4__this") return "this";
            int end = name.IndexOf('>');
            return name.StartsWith('<') && end > 1 ? name[1..end] : name;
        }

        T Read<T>(ulong at) where T : unmanaged =>
            memory.Read(at, out T value) ? value : throw new IOException();

        ulong Pointer(ulong at) => memory.ReadPointer(at, out ulong value) ? value : throw new IOException();

        static void Try(Action read)
        {
            try { read(); }
            catch (Exception) { }   // one unreadable value must not stop the rest
        }

        /// A string in quotes, or null when empty; text over 2,000 characters is cut.
        static string? Text(ClrObject obj)
        {
            string text = obj.AsString(2001) ?? "";
            if (text.Length == 0) return null;
            return text.Length > 2000 ? $"\"{Escape(text[..2000])}\"..." : $"\"{Escape(text)}\"";
        }

        static string Escape(string text)
        {
            var sb = new StringBuilder();
            foreach (char c in text)
                sb.Append(c switch
                {
                    '\\' => "\\\\",
                    '"' => "\\\"",
                    '\n' => "\\n",
                    '\r' => "\\r",
                    '\t' => "\\t",
                    _ when char.IsControl(c) || char.IsSurrogate(c) && text.Length == 1 => $"\\u{(int)c:x4}",
                    _ => c.ToString()
                });
            return sb.ToString();
        }
    }

    // ------------------------------------------------- RAM as text (from csvars.cs)

    /// Turns the objects of a program into "name = value" lines, printed with Console.WriteLine.
    sealed class Dumper(ClrRuntime runtime, string? find, string? typeName, int maxItems, bool all, bool textOnly = false)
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
            Console.WriteLine("\n===== OBJECTS THEY POINT TO =====");
            for (int n = 0; n < 500 && related.TryDequeue(out ulong id); n++)
                if (heap.GetObject(id).Type is { } type && !written.Contains(id))
                    Members(type, id, interior: false, id);
        }

        // ---------------------------------------------------------- what to list

        /// Static variables: one per class, shared by the whole program.
        public void Statics()
        {
            Console.WriteLine("===== STATIC VARIABLES =====\n");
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
        /// Stops after the first 50,000 objects of the heap.
        public void Objects()
        {
            const int maxLoop = 500000;
            int loops = 0;
            Console.WriteLine("\n===== OBJECTS =====");
            foreach (ClrObject obj in heap.EnumerateObjects())
            {
                if (++loops > maxLoop)
                {
                    Console.WriteLine($"\n(stopped after {maxLoop} objects)");
                    break;
                }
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
                // textOnly: text values only (no numbers, bools, lists, references), and not empty.
                if (textOnly && field.ElementType != ClrElementType.String) continue;
                string value = Try(() => Value(field.ElementType, field.Type, field.GetAddress(address, interior), 0));
                if (textOnly && value is "null" or "\"\"") continue;
                lines.Add($"    {name} = {value}");
            }
            if (find != null)
                lines.RemoveAll(l => !l.Contains(find, StringComparison.OrdinalIgnoreCase));
            if (lines.Count == 0) return;
            Console.WriteLine($"\n{CleanType(type.Name)}@{id:x}");
            foreach (string line in lines) Console.WriteLine(line);
            Count += lines.Count;
        }

        void Line(string line)
        {
            if (find != null && !line.Contains(find, StringComparison.OrdinalIgnoreCase)) return;
            Console.WriteLine(line);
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
                Console.WriteLine($"===== {CleanType(root.Type!.Name)}@{root.Address:x} =====\n");
                foreach (var (key, (value, source)) in settings)
                    Line($"{key} = {value}   ({source})");
                Console.WriteLine();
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
                    '\\' => "\\\\",
                    '"' => "\\\"",
                    '\n' => "\\n",
                    '\r' => "\\r",
                    '\t' => "\\t",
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
}
