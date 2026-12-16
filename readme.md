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


### Set up nuget publish
[packages/Csnet.Shared/readme.md](packages/Csnet.Shared/readme.md)

### SDocker file for Api
[src/Apis/Csnet.PrivateApi/readme.md](src/Apis/Csnet.PrivateApi/readme.md)
[src/Apis/Csnet.PublicApi/readme.md](src/Apis/Csnet.PublicApi/readme.md)

### Local stack (APIs + PostgreSQL)
[deploy/readme.md](deploy/readme.md)

