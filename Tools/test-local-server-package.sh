#!/usr/bin/env bash
set -e

cat > ./NuGet.Config <<'EOF'
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <config>
    <add key="globalPackagesFolder" value="./obj/package-cache" />
  </config>
  <packageSources>
    <clear />
    <add key="local" value="/Users/fantasy/Code/Git/Fantasy/nupkg" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="local"><package pattern="Fantasy-Next.Server" /></packageSource>
    <packageSource key="nuget.org"><package pattern="*" /></packageSource>
  </packageSourceMapping>
</configuration>
EOF

dotnet pack /Users/fantasy/Code/Git/Fantasy/Packages/Server/Fantasy-Next.Server/Fantasy-Next.Server.csproj -c Release
rm -rf ./obj/package-cache/fantasy-next.server/1.0.0
dotnet restore --configfile ./NuGet.Config --force
dotnet build -c Release --no-restore --no-incremental --disable-build-servers
dotnet run -c Release --no-build
