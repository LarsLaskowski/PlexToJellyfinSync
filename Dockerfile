# Both base images are pinned by tag and multi-architecture index digest in the FROM line itself, the only place
# Dependabot's docker updates read (decision 0034).
FROM mcr.microsoft.com/dotnet/sdk:11.0-alpine@sha256:92a0af16d2c12d44bcbac29e985153764654e7242a42f3627cb5e03aa0a71a73 AS build
WORKDIR /src

COPY Directory.Build.props Directory.Packages.props PlexToJellyfinSync.slnx ./
COPY src/PlexToJellyfinSync/PlexToJellyfinSync.csproj src/PlexToJellyfinSync/
COPY src/PlexToJellyfinSync.Core/PlexToJellyfinSync.Core.csproj src/PlexToJellyfinSync.Core/
COPY src/PlexToJellyfinSync.Data/PlexToJellyfinSync.Data.csproj src/PlexToJellyfinSync.Data/
COPY src/PlexToJellyfinSync.Service/PlexToJellyfinSync.Service.csproj src/PlexToJellyfinSync.Service/
RUN dotnet restore src/PlexToJellyfinSync/PlexToJellyfinSync.csproj

COPY . .
RUN dotnet publish src/PlexToJellyfinSync/PlexToJellyfinSync.csproj -c Release -o /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:11.0-alpine@sha256:2ed709f1f77e0d3fd033bbf28d8b183ad636e0fe7aae11eb6a58c78b5d5ea11c

# The label names the image and tag of the runtime FROM line above and is edited together with it.
LABEL org.opencontainers.image.base.name="mcr.microsoft.com/dotnet/aspnet:11.0-alpine"
LABEL org.opencontainers.image.description="Cyclically syncs Plex watch state into Jellyfin NFO files"
LABEL org.opencontainers.image.licenses="MIT"

WORKDIR /app
EXPOSE 8080
ENV ASPNETCORE_URLS=http://+:8080

COPY --from=build /app/publish .

# COPY --from leaves everything owned by root; give the non-root user below read/write
# access to its own app directory before switching to it.
RUN chown -R "$APP_UID:$APP_UID" /app

# Run as the base image's predefined non-root user instead of root; the mounted media
# and /config volumes must be writable by this UID (check it with `docker run --rm <image> id`).
USER $APP_UID

ENTRYPOINT ["dotnet", "PlexToJellyfinSync.dll"]
