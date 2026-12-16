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

    /// For each running .NET program, prints its ASP.NET Core settings
    /// (builder.Configuration) with their source, like "csvars PID --config".
    /// Each program is read from a snapshot: it keeps running.
    /// The output holds passwords and keys in plain text.
    public void Config()
    {
        int count = 0;
        foreach (Process p in Process.GetProcesses())
        {
            int pid; string name;
            using (p)
            {
                if (p.Id == Environment.ProcessId || !UsesDotNet(p)) continue;
                pid = p.Id; name = p.ProcessName;
            }
            count++;
            Console.WriteLine($"########## {name} (PID {pid}) ##########");
            try
            {
                var configurations = ReadConfig(pid);
                if (configurations.Count == 0)
                    Console.WriteLine("No ASP.NET Core configuration found.");
                foreach (var (root, settings) in configurations)
                {
                    Console.WriteLine($"===== {root} =====");
                    foreach (var (key, (value, source)) in settings)
                        Console.WriteLine($"{key} = {value}   ({source})");
                }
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

    /// The configurations found in one program, biggest first. Chained ones
    /// (a configuration inside another) are merged into the one that holds them.
    static List<(string Root, SortedDictionary<string, (string Value, string Source)> Settings)> ReadConfig(int pid)
    {
        using DataTarget data = DataTarget.CreateSnapshotAndAttach(pid);
        if (data.ClrVersions.Length == 0)
            throw new InvalidOperationException("no .NET runtime in it (Native AOT or Unity?).");
        using ClrRuntime runtime = OpenRuntime(data.ClrVersions[0], pid);
        if (!runtime.Heap.CanWalkHeap)
            throw new InvalidOperationException("it was in the middle of a memory clean-up. Try again.");
        return new ConfigReader(runtime).Read();
    }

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
        return File.Exists(path) ? clr.CreateRuntime(path, ignoreMismatch: true) : clr.CreateRuntime();
    }

    /// Reads builder.Configuration: ConfigurationManager > _providerManager > _refCountedProviders
    /// > _providers (or ConfigurationRoot > _providers), then each provider's Data.
    /// When a key is in several providers, the last one wins.
    sealed class ConfigReader(ClrRuntime runtime)
    {
        const string Ns = "Microsoft.Extensions.Configuration.";
        readonly ClrHeap heap = runtime.Heap;
        readonly IDataReader memory = runtime.DataTarget.DataReader;

        public List<(string, SortedDictionary<string, (string, string)>)> Read()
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
                        .Select(f => ($"{f.Root.Type!.Name}@{f.Root.Address:x}", f.Settings))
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
                    '\\' => "\\\\", '"' => "\\\"", '\n' => "\\n", '\r' => "\\r", '\t' => "\\t",
                    _ when char.IsControl(c) || char.IsSurrogate(c) && text.Length == 1 => $"\\u{(int)c:x4}",
                    _ => c.ToString()
                });
            return sb.ToString();
        }
    }
}
