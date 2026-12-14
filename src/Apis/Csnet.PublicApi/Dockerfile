# syntax=docker/dockerfile:1
# ^ uses the latest Dockerfile 1.x syntax (needed for "RUN --mount=type=secret,...,env=...")


# -----------------------------------------------------------------------------
# STAGE 1 — restore
# Goal : download the NuGet packages, create the obj/ folders.
# Input: NuGet.config + the 4 .csproj files ONLY (no .cs) -> this layer is
#        re-used from cache as long as no csproj / NuGet.config changes.
# -----------------------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS restore

WORKDIR /source

COPY NuGet.config ./

COPY src/Libs/Csnet.LibA/Csnet.LibA.csproj             src/Libs/Csnet.LibA/
COPY src/Libs/Csnet.LibB/Csnet.LibB.csproj             src/Libs/Csnet.LibB/
COPY src/Libs/Csnet.LibC/Csnet.LibC.csproj             src/Libs/Csnet.LibC/
COPY src/Apis/Csnet.PublicApi/Csnet.PublicApi.csproj src/Apis/Csnet.PublicApi/

# The token is mounted as an env var for THIS command only:
#   - it is not written in any layer
#   - it does not appear in "docker history"
RUN --mount=type=secret,id=GITHUB_USERNAME,env=GITHUB_USERNAME \
    --mount=type=secret,id=GITHUB_TOKEN,env=GITHUB_TOKEN \
    dotnet restore src/Apis/Csnet.PublicApi/Csnet.PublicApi.csproj
# alternative (older Dockerfile syntax, secret mounted as a file in /run/secrets):
#   RUN --mount=type=secret,id=GITHUB_TOKEN \
#       GITHUB_USERNAME=imadhou GITHUB_TOKEN=$(cat /run/secrets/GITHUB_TOKEN) \
#       dotnet restore src/Apis/Csnet.PublicApi/Csnet.PublicApi.csproj
# alternative (MSBuild target):
#   dotnet msbuild -t:Restore src/Apis/Csnet.PublicApi/Csnet.PublicApi.csproj
#
# NEVER: ARG GITHUB_TOKEN / ENV GITHUB_TOKEN -> the value stays in the image metadata.

# /source at the end of stage 1:
# /source
# ├── NuGet.config
# └── src
#     ├── Apis
#     │   └── Csnet.PublicApi
#     │       ├── Csnet.PublicApi.csproj
#     │       └── obj/   project.assets.json, *.nuget.g.props, *.nuget.g.targets
#     └── Libs
#         ├── Csnet.LibA
#         │   ├── Csnet.LibA.csproj
#         │   └── obj/   project.assets.json  (lists Csnet.Shared 1.0.1)
#         ├── Csnet.LibB
#         │   ├── Csnet.LibB.csproj
#         │   └── obj/   project.assets.json
#         └── Csnet.LibC
#             ├── Csnet.LibC.csproj
#             └── obj/   project.assets.json
#
# /root/.nuget/packages
# └── csnet.shared/1.0.1/lib/net10.0/Csnet.Shared.dll   <- downloaded from GitHub Packages


# -----------------------------------------------------------------------------
# STAGE 2 — build
# Goal : compile. Produces obj/Release and bin/Release for each project.
# Input: the source code (.cs, appsettings*.json, ...) of the 4 projects.
# -----------------------------------------------------------------------------
FROM restore AS build

# Only the folders this API needs -> a change in PrivateApi does not
# invalidate this layer. bin/ and obj/ of your machine are excluded by .dockerignore,
# so the obj/ created in stage 1 is kept.
COPY src/Libs/Csnet.LibA/             src/Libs/Csnet.LibA/
COPY src/Libs/Csnet.LibB/             src/Libs/Csnet.LibB/
COPY src/Libs/Csnet.LibC/             src/Libs/Csnet.LibC/
COPY src/Apis/Csnet.PublicApi/       src/Apis/Csnet.PublicApi/
# alternative (simpler, less cache-friendly):
#   COPY src/ src/

# --no-restore: packages are already there (stage 1), and no token is needed anymore.
RUN dotnet build src/Apis/Csnet.PublicApi/Csnet.PublicApi.csproj \
    -c Release \
    --no-restore
# alternative (MSBuild target):
#   dotnet msbuild -t:Build -p:Configuration=Release src/Apis/Csnet.PublicApi/Csnet.PublicApi.csproj

# /source at the end of stage 2 (stage 1 content + sources + outputs):
# /source/src
# ├── Apis
# │   └── Csnet.PublicApi
# │       ├── Program.cs, Options/, Properties/launchSettings.json, appsettings*.json
# │       ├── obj/Release/net10.0/   intermediate files (Csnet.PublicApi.dll, ...)
# │       └── bin/Release/net10.0/
# │           ├── Csnet.PublicApi            (apphost, Linux executable)
# │           ├── Csnet.PublicApi.dll
# │           ├── Csnet.PublicApi.deps.json
# │           ├── Csnet.PublicApi.runtimeconfig.json
# │           ├── Csnet.LibC.dll  Csnet.LibB.dll  Csnet.LibA.dll  Csnet.Shared.dll   <- copied dependencies
# │           └── appsettings*.json   (if present)
# └── Libs
#     ├── Csnet.LibA/  *.cs, obj/Release/..., bin/Release/net10.0/Csnet.LibA.dll
#     ├── Csnet.LibB/  *.cs, obj/Release/..., bin/Release/net10.0/Csnet.LibB.dll
#     └── Csnet.LibC/  *.cs, obj/Release/..., bin/Release/net10.0/Csnet.LibC.dll


# -----------------------------------------------------------------------------
# STAGE 3 — publish
# Goal : collect ONLY what the app needs to run, into one folder (/app/publish).
# -----------------------------------------------------------------------------
FROM build AS publish

# --no-build: re-use the binaries from stage 2.
RUN dotnet publish src/Apis/Csnet.PublicApi/Csnet.PublicApi.csproj \
    -c Release \
    --no-build \
    -o /app/publish
# alternative (MSBuild target):
#   dotnet msbuild -t:Publish -p:Configuration=Release -p:NoBuild=true -p:PublishDir=/app/publish/ src/Apis/Csnet.PublicApi/Csnet.PublicApi.csproj
#
# stages 2 + 3 replaced by one command (drop --no-build, remove stage 2):
#   dotnet publish src/Apis/Csnet.PublicApi/Csnet.PublicApi.csproj -c Release --no-restore -o /app/publish
# stages 1 + 2 + 3 replaced by one command (but the token would be needed here):
#   dotnet publish src/Apis/Csnet.PublicApi/Csnet.PublicApi.csproj -c Release -o /app/publish

# /app at the end of stage 3:
# /app/publish
# ├── Csnet.PublicApi            (apphost)
# ├── Csnet.PublicApi.dll
# ├── Csnet.PublicApi.deps.json
# ├── Csnet.PublicApi.runtimeconfig.json
# ├── Csnet.LibC.dll
# ├── Csnet.LibB.dll
# ├── Csnet.LibA.dll
# ├── Csnet.Shared.dll
# ├── web.config                  (added by the Web SDK, used only by IIS)
# └── appsettings*.json           (published automatically by the Web SDK, if present)
#     launchSettings.json is NOT published (local dev only)


# -----------------------------------------------------------------------------
# STAGE 4 — final
# Goal : the image that runs. ASP.NET Core runtime only: no SDK, no sources,
#        no NuGet.config, no token.
# -----------------------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final

WORKDIR /app

COPY --from=publish /app/publish .

# Config source 1 — appsettings.json: already in /app (copied just above).
# The environment picks appsettings.{Environment}.json; default is Production.
ENV ASPNETCORE_ENVIRONMENT=Production

# Config source 2 — DB connection string: env var, given at "docker run":
#   -e ConnectionStrings__Default="..."         ("__" = ":" -> ConnectionStrings:Default)
#   Not set here: it changes per environment and it may contain a password.

# Config source 3 — external API key: a file mounted at runtime, never in the image:
#   /run/secrets/ExternalApi__ApiKey             (file name = key, content = value)
#   Read by ASP.NET Core only if Program.cs adds the key-per-file provider:
#     builder.Configuration.AddKeyPerFile("/run/secrets", optional: true);

# The aspnet image listens on 8080 by default (ASPNETCORE_HTTP_PORTS=8080).
# EXPOSE documents it; publishing the port is done with "docker run -p".
EXPOSE 8080

# Non-root user that exists in the official .NET images (APP_UID=1654).
USER $APP_UID

ENTRYPOINT ["dotnet", "Csnet.PublicApi.dll"]
# alternative (apphost, no "dotnet" host command):
#   ENTRYPOINT ["./Csnet.PublicApi"]

# /app at the end of stage 4 (= the whole image content we added):
# /app
# ├── Csnet.PublicApi
# ├── Csnet.PublicApi.dll
# ├── Csnet.PublicApi.deps.json
# ├── Csnet.PublicApi.runtimeconfig.json
# ├── Csnet.LibC.dll  Csnet.LibB.dll  Csnet.LibA.dll  Csnet.Shared.dll
# ├── web.config
# └── appsettings*.json
#
# at "docker run" time (not in the image):
# /run/secrets/ExternalApi__ApiKey       <- mounted volume / compose secret / k8s secret
# env ConnectionStrings__Default         <- -e / compose environment / k8s secret
