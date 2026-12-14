dotnet pack

dotnet nuget push Csnet.Shared/bin/Release/Csnet.Shared.1.0.0.nupkg -k $env:GITHUB_TOKEN -s https://nuget.pkg.github.com/imadhou/index.json --skip-duplicate --no-symbols

dotnet restore Csnet.slnx

dotnet restore --no-cache

dotnet add src/Libs/Csnet.LibA/Csnet.LibA.csproj package Csnet.Shared --version 1.0.1