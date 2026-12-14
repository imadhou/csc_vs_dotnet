
## Private NuGet package

`Csnet.Shared` is published to **GitHub Packages**, the private NuGet feed of the: `https://nuget.pkg.github.com/imadhou/index.json`.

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