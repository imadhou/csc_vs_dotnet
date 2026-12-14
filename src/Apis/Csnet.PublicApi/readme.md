# Csnet.PublicApi
[Dockerfile](Dockerfile)

Dependency chain built in the image:

```
Csnet.PublicApi -> Csnet.LibC -> Csnet.LibB -> Csnet.LibA -> Csnet.Shared (NuGet, private GitHub feed)
```

Build: the context is the **repo root** (the image needs `NuGet.config` and `src/Libs/`). `-f` only says which Dockerfile to read.

```powershell
docker build `
  -f src/Apis/Csnet.PublicApi/Dockerfile `
  --secret id=GITHUB_USERNAME,env=GITHUB_USERNAME `
  --secret id=GITHUB_TOKEN,env=GITHUB_TOKEN `
  -t csnet-publicapi `
  .
```

- The `--secret` flags pass the GitHub token to `dotnet restore` only. It is never stored in the image.
- To stop at one stage and inspect it, add `--target restore`, `--target build` or `--target publish`.

Run: each of the 3 config sources is given in a different way.

```powershell
docker run --name csnet-publicapi -p 8080:8080 `
  -e ConnectionStrings__Default="Server=db;Database=csnet;..." `
  -v ${PWD}/deploy/secrets:/run/secrets:ro `
  csnet-publicapi
```

| Config | Source | Where it comes from |
|---|---|---|
| general settings | `appsettings.json` | inside the image (published with the app) |
| DB connection string | env var `ConnectionStrings__Default` | `docker run -e` |
| external API key | file `/run/secrets/ExternalApi__ApiKey` | volume mounted from `deploy/secrets/` |
