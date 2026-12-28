# FleetSync API production image. Build from the repository root (global.json lives there):
#   docker build -f apps/api/Dockerfile -t fleetsync-api:latest .

# ---- build: full SDK, thrown away after publish ----
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# global.json pins the SDK; Directory.* (if any, at the root or in apps/api) apply MSBuild settings to every
# project. A wildcard that matches nothing is skipped, so these lines work before such files exist.
COPY global.json Directory.* ./
COPY apps/api/Directory.* apps/api/
COPY apps/api/src apps/api/src

# The cache mount keeps NuGet packages between builds on this machine without putting them in a layer.
RUN --mount=type=cache,id=nuget,target=/root/.nuget/packages \
    dotnet publish apps/api/src/FleetSync.Api/FleetSync.Api.csproj \
        -c Release -o /app/publish /p:UseAppHost=false

# ---- runtime: ASP.NET Core only, no SDK or source ----
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

# Writable folder for everything the API saves (draft evidence, staff documents, emails), owned by the
# non-root app user; point every storage path under /app/data. A named volume mounted
# here starts as a copy of this folder, ownership included, so the app user can write to it.
RUN mkdir -p /app/data/evidence && chown -R "$APP_UID" /app/data

# App files stay owned by root: the app can read them but not change them.
COPY --from=build /app/publish .

ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080

USER $APP_UID
ENTRYPOINT ["dotnet", "FleetSync.Api.dll"]
