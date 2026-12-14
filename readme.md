# Csnet: CI/CD demo for a .NET solution

A demo .NET 10 solution used to show a complete CI/CD pipeline: build, test, private NuGet package, Docker images and deployment.
The code itself is minimal on purpose: libraries print "Hello World" and each API has a single endpoint.

## Projects

| Project | Type | Depends on | Role |
|---|---|---|---|
| `Csnet.Shared` | class library, **NuGet package** | – | shared code, published to a private NuGet feed |
| `Csnet.LibA` | class library | `Csnet.Shared` (NuGet) | bottom of the library chain |
| `Csnet.LibB` | class library | `Csnet.LibA` | middle of the chain |
| `Csnet.LibC` | class library | `Csnet.LibB` | top of the chain |
| `Csnet.PublicApi` | ASP.NET Core API | `Csnet.LibC` | public endpoint, open to anyone |
| `Csnet.PrivateApi` | ASP.NET Core API | `Csnet.LibB` | internal endpoint, protected by an API key |
| `Csnet.Libs.Tests` | xUnit tests | LibA, LibB, LibC | unit tests for the libraries |
| `Csnet.Apis.Tests` | xUnit tests | PublicApi, PrivateApi | integration tests for the APIs |

## Dependency graph

```
Csnet.Shared  (NuGet package, private feed)
      ▲  PackageReference
   LibA ◀── LibB ◀── LibC
              ▲        ▲
       PrivateApi   PublicApi
```

- **PackageReference** (`Csnet.Shared`): consumed as a published package with a version, from the private feed.
- **ProjectReference** (everything else): built together from source, in dependency order.

## Folder structure

```
dotnet_cicd/
├── .github/
│   └── workflows/                      ← CI/CD pipelines (GitHub Actions)
│
├── packages/                           ← code shipped as NuGet packages, versioned on its own
│   ├── Packages.slnx
│   └── Csnet.Shared/
│
├── src/
│   ├── Libs/                           ← class libraries
│   │   ├── Csnet.LibA/
│   │   ├── Csnet.LibB/
│   │   └── Csnet.LibC/
│   └── Apis/                           ← deployable applications
│       ├── Csnet.PublicApi/
│       │   └── Options/                ← strongly typed configuration classes
│       └── Csnet.PrivateApi/
│           └── Options/
│
├── tests/
│   ├── Csnet.Libs.Tests/
│   └── Csnet.Apis.Tests/
│
├── deploy/                             ← how the APIs run outside a developer machine
│   ├── k8s/                            ← Kubernetes manifests
│   └── secrets/                        ← local secret files (git-ignored)
│
├── Csnet.slnx                          ← main solution: src/ + tests/
├── NuGet.config                        ← package sources: nuget.org + private GitHub feed
├── .gitignore
└── readme.md
```

## Solutions

| Solution | Contains | Why separate |
|---|---|---|
| `Csnet.slnx` | `src/` and `tests/` | everything built, tested and deployed together |
| `packages/Packages.slnx` | `Csnet.Shared` | released on its own schedule; the main solution only consumes it from the feed |

## Private NuGet package

`Csnet.Shared` is published to **GitHub Packages**, the private NuGet feed of the `imadhou` account:
`https://nuget.pkg.github.com/imadhou/index.json`.
The package is linked to this repository (`RepositoryUrl`) and follows its visibility.

### How it fits together

```
packages/Csnet.Shared ──dotnet pack──▶ Csnet.Shared.<version>.nupkg ──dotnet nuget push──▶ GitHub Packages
                                                                                              │
src/Libs/Csnet.LibA  ◀──dotnet restore (NuGet.config, PackageReference Csnet.Shared)──────────┘
```

| File | Role |
|---|---|
| `packages/Csnet.Shared/Csnet.Shared.csproj` | package metadata: `PackageId`, `Version`, `Authors`, `Description`, `RepositoryUrl`, readme |
| `packages/Csnet.Shared/readme.md` | readme shipped inside the package |
| `NuGet.config` | sources (`nuget.org`, `github`), source mapping (`Csnet.*` only from `github`), credentials from environment variables |
| `src/Libs/Csnet.LibA/Csnet.LibA.csproj` | `PackageReference` to `Csnet.Shared` with a fixed version |

### One-time setup (developer machine)

1. GitHub → Settings → Developer settings → Personal access tokens → **Tokens (classic)**: create a token with `write:packages` (includes `read:packages`). Fine-grained tokens are not supported by the NuGet feed.
2. Set the environment variables read by `NuGet.config` (never commit the token):
   - `GITHUB_USERNAME`: the GitHub user name
   - `GITHUB_TOKEN`: the token

### Publish a version

```bash
# 1. raise <Version> in packages/Csnet.Shared/Csnet.Shared.csproj
dotnet pack packages/Csnet.Shared -c Release
dotnet nuget push packages/Csnet.Shared/bin/Release/Csnet.Shared.<version>.nupkg \
  -k $GITHUB_TOKEN -s https://nuget.pkg.github.com/imadhou/index.json --skip-duplicate --no-symbols
```

The package then appears under the profile's **Packages** tab and on the repository page.

### Consume a version

```bash
dotnet add src/Libs/Csnet.LibA package Csnet.Shared --version <version>
dotnet restore Csnet.slnx
```

### Rules

- A version can be pushed only once: every change needs a new version (`1.0.1`, `1.1.0`, ...).
- `--skip-duplicate` makes a push of an existing version a no-op instead of an error.
- Restored packages are cached in `~/.nuget/packages`; `dotnet restore --no-cache` bypasses the HTTP cache when a new version is not found yet.
- In CI, the workflow's built-in `GITHUB_TOKEN` replaces the personal token: `packages: read` to restore, `packages: write` to publish.
