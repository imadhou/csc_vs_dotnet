# Build .net project using c# compiler (csc) vs MsBuild (dotnet build)
- Compil with and without references.
- Build a csproj with and without references
- Build a solution (slnx) with and without references

Same scenario at every step:
- **A**: standalone program (exe)
- **B**: library (dll)
- **AB**: program (exe) that uses B

---

# csc_compile

Compile by hand with `csc`. See /cs_compile.

```
cs_compile/
├── A.cs
├── B.cs
└── AB.cs
```

- A is standalone => direct compile: `csc A.cs` => `A.exe`.
- AB depends on B:
    - B compiles to a .dll first => `csc /target:library B.cs` => `B.dll`.
    - AB compiles to an exe and references B.dll => `csc /r:B.dll AB.cs` => `AB.exe`.

| csc option | Meaning |
|---|---|
| `/target:exe` (default) | build a program (needs an entry point) |
| `/target:library` | build a library (`.dll`) |
| `/r:B.dll` | reference another assembly |

- In Git Bash, `/r:` gets rewritten as a path → use `-r:B.dll` / `-target:library` instead (or run in cmd / PowerShell).
- `C:\Windows\Microsoft.NET\Framework\...\csc.exe` only supports **C# 5**. For modern C#, use `dotnet` (below).

---

# dotnet_build

Build with the `dotnet` CLI (MSBuild).

## multiple csproj without solution

A `.csproj` replaces the csc options: MSBuild reads it and calls the compiler for you.

### Without references (A)

```
csproj/
└── A/
    ├── A.csproj
    └── Program.cs
```

```bash
dotnet new console -n A -o A     # generate a console project
dotnet build A/A.csproj          # build: produces dll, exe, configs, metadata...
dotnet run --project A           # run the project
```

#### A.csproj (executable)

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>                 <!-- = /target:exe -->
    <TargetFramework>net10.0</TargetFramework>   <!-- .NET version -->
    <ImplicitUsings>enable</ImplicitUsings>      <!-- auto "using System;" etc. -->
    <Nullable>enable</Nullable>                  <!-- nullable warnings -->
  </PropertyGroup>
</Project>
```

#### bin/ — build output (what runs)

```
A/bin/
└── Debug/                            ← configuration (Debug or Release)
    └── net10.0/                      ← target framework
        ├── A.dll                     ← compiled code (the assembly)
        ├── A.exe                     ← native launcher (Windows) that starts .NET and loads A.dll
        ├── A.pdb                     ← debug symbols (maps compiled code to .cs lines)
        ├── A.deps.json               ← dependencies and where to find them
        └── A.runtimeconfig.json      ← which .NET runtime version to start
```

| File | Purpose |
|---|---|
| `*.dll` | The assembly: IL code + metadata. |
| `*.exe` | Launcher only (exe projects). `dotnet A.dll` does the same thing. |
| `*.pdb` | Debugger info: breakpoints, line numbers in stack traces. |
| `*.deps.json` | Tells the runtime which assemblies the project depends on. |
| `*.runtimeconfig.json` | Tells the runtime which framework to load (exe projects only). |

- `dotnet build -c Release` → `bin/Release/net10.0/` (optimised).
- Run A: `dotnet run --project A` or `A/bin/Debug/net10.0/A.exe`.

#### obj/ — intermediate build files (the build's workspace)

```
A/obj/
├── project.assets.json                 ← restore result: resolved dependencies
├── project.nuget.cache                 ← restore cache
└── Debug/
    └── net10.0/
        ├── A.dll                       ← compiled here first, then copied to bin/
        ├── A.pdb
        ├── apphost.exe                 ← template for A.exe (exe projects only)
        ├── A.AssemblyInfo.cs           ← generated: version / company attributes
        ├── A.GlobalUsings.g.cs         ← generated: implicit usings
        └── *.cache                     ← incremental build info
```

- `bin/` and `obj/` are generated: don't edit them, don't commit them (`dotnet new gitignore`).
- `obj/` is what makes builds incremental: unchanged steps are skipped.
- `dotnet clean` or deleting both folders forces a full rebuild.

### With references (AB → B)

```
csproj/
├── B/
│   ├── B.csproj
│   └── Greeter.cs
└── AB/
    ├── AB.csproj
    └── Program.cs
```

```bash
dotnet new classlib -n B  -o B     # generate a class library project
dotnet new console  -n AB -o AB    # generate a console project
dotnet add AB reference B          # writes <ProjectReference> into AB.csproj

dotnet build AB                    # builds B first, then AB
dotnet run --project AB
```

#### B.csproj

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <!-- no OutputType => SDK default = Library => /target:library -->
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>
</Project>
```

- How dotnet knows B is a library: no `<OutputType>` → SDK default `Library`.
  Check it: `dotnet msbuild B/B.csproj -getProperty:OutputType` → `Library`
- `dotnet build B` alone → `B/bin/Debug/net10.0/` contains `B.dll`, `B.pdb`, `B.deps.json` only: no `.exe`, no `runtimeconfig.json`.
- `dotnet run --project B` fails: a library has nothing to run.

#### AB.csproj

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="..\B\B.csproj" />   <!-- = /r:B.dll -->
  </ItemGroup>
</Project>
```
- The path in `<ProjectReference>` is relative to the `.csproj` file.

#### bin/ — B.dll is copied next to the exe

```
AB/bin/
└── Debug/
    └── net10.0/
        ├── AB.dll
        ├── AB.exe
        ├── AB.pdb
        ├── AB.deps.json              ← lists B as a dependency
        ├── AB.runtimeconfig.json
        ├── B.dll                     ← copied from B/bin, needed at run time
        └── B.pdb
```

#### What `dotnet build AB` does

```
1. restore  → AB/obj/project.assets.json          (resolve references)
2. build B  → B/bin/Debug/net10.0/B.dll            (dependencies first)
3. compile  → csc *.cs /r:B.dll ...  → AB/obj/.../AB.dll
4. copy     → AB/bin/.../AB.dll, B.dll, exe, json files
```
- See the real csc command: `dotnet build AB -v detailed`, then search the output for `csc`.

## With a solution (slnx)

A solution only **lists projects** so you can build, open and debug them together. It's used by tools (Visual Studio, Rider, the dotnet CLI), never by the runtime, and it's **optional**.

```
dotnet_build/
├── dotnet_build.slnx
├── A/
│   ├── A.csproj
│   └── Program.cs.cs
├── B/
│   ├── B.csproj
│   └── B.cs
└── AB/
    ├── AB.csproj      ← references B
    └── AB.cs
```

Run from `dotnet_build/`:

```bash
dotnet new sln -n dotnet_build           # dotnet_build.slnx (.slnx is the default since .NET 10)
dotnet sln dotnet_build.slnx add A/A.csproj B/B.csproj AB/AB.csproj

dotnet build                             # finds dotnet_build.slnx, builds B before AB
dotnet run --project AB
```

- `-n` sets the file name. Without it, `dotnet new sln` uses the folder name (here `dotnet_build`).
- Keep only one `.sln`/`.slnx` in the folder, otherwise `dotnet build` doesn't know which one to use and you must name it: `dotnet build dotnet_build.slnx`.
- `dotnet sln list` shows the projects in the solution; `dotnet sln remove <csproj>` takes one out.

### dotnet_build.slnx

```xml
<Solution>
  <Project Path="A/A.csproj" />
  <Project Path="AB/AB.csproj" />
  <Project Path="B/B.csproj" />
</Solution>
```

- `dotnet sln add` sorts the entries by path. Order doesn't matter: the build order comes from `<ProjectReference>`, not from the solution.
- Paths are relative to the `.slnx` file.
- Old format: `.sln` (text with GUIDs). Convert with `dotnet sln dotnet_build.sln migrate`.
- Solution folders (`<Folder Name="/src/">`) are **virtual**: they group projects in Visual Studio but create nothing on disk.

| | csproj | slnx |
|---|---|---|
| Used by | MSBuild (the build) | tools: VS, Rider, dotnet CLI |
| Required | ✓ to build | ✗ optional |
| Produces | one assembly (`.dll`) | nothing |
| Contains | build settings, packages, references | list of projects (+ virtual folders) |

## Summary

```
.slnx   → lists the projects                  (for tools)
.csproj → how to build one project            (for MSBuild → csc)
.cs     → source code                         (for the compiler)
.dll    → what .NET actually runs             (bin/)
```

```
dotnet build AB -v detailed     # the log shows MSBuild targets and the Csc task with its /r: options
dotnet msbuild AB -t:Build      # same build, called directly (no auto restore)
```

```
dotnet build	#A friendly shortcut: MSBuild with restore plus the Build target
dotnet msbuild	#Direct access to the SDK's MSBuild (any target, any option)```
