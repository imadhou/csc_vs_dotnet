using System.Diagnostics;

namespace Csvars;

/// The features of csvars.cs as a class, so another program can call them.
/// Package needed later, for reading memory: Microsoft.Diagnostics.Runtime 4.2.751201.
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
}
