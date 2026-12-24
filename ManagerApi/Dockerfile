# syntax=docker/dockerfile:1

# Both build stages run on the machine doing the building, whatever the image is for. What they
# produce is the same for every architecture, and the final stage only copies files, so an arm64
# image is made on an x64 machine (or the other way around) without emulating anything.
FROM --platform=$BUILDPLATFORM node:24-slim AS frontend-build
WORKDIR /src/electron-ui

# The desktop shell's browser is a 100 MB download the web page has no use for.
ENV ELECTRON_SKIP_BINARY_DOWNLOAD=1
COPY electron-ui/package*.json ./
RUN npm ci --no-audit --no-fund

COPY electron-ui/ ./
RUN npm run build

FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS backend-build
WORKDIR /src

COPY AudioFileSorter/AudioFileSorter.csproj AudioFileSorter/
COPY ManagerApi/ManagerApi.csproj ManagerApi/
RUN dotnet restore ManagerApi/ManagerApi.csproj

COPY AudioFileSorter/ AudioFileSorter/
COPY ManagerApi/ ManagerApi/

# What the app calls itself, on the page and in "version". Without it the project's own is used.
ARG VERSION=
# Framework-dependent, with no launcher of its own: only the runtime in the final image is specific
# to an architecture.
RUN dotnet publish ManagerApi/ManagerApi.csproj -c Release --no-restore -o /app/publish \
        -p:UseAppHost=false -p:DebugType=none ${VERSION:+-p:Version="$VERSION"}

# The Ubuntu image rather than a smaller one. Alpine's and the chiselled variants leave out ICU,
# without which .NET silently stops recognizing two spellings of an accented name as the same
# folder, and the entry point needs the shell and setpriv.
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app

ARG VERSION=
LABEL org.opencontainers.image.title="OpenAudible Book Organizer" \
      org.opencontainers.image.description="Sorts an OpenAudible library into Author / Series / Book folders, from a web page, on a schedule or from the command line." \
      org.opencontainers.image.source="https://github.com/orbitalteapot/OpenAudible-BookOrganizer" \
      org.opencontainers.image.documentation="https://github.com/orbitalteapot/OpenAudible-BookOrganizer#readme" \
      org.opencontainers.image.licenses="GPL-3.0-only" \
      org.opencontainers.image.version="$VERSION"

COPY --chmod=755 docker/entrypoint.sh /usr/local/bin/book-organizer
COPY LICENSE ./
COPY --from=backend-build /app/publish ./
COPY --from=frontend-build /src/electron-ui/dist ./wwwroot

# The backend listens on loopback unless told otherwise; a container has to accept connections
# from outside itself for the published port to work.
ENV ASPNETCORE_URLS=http://0.0.0.0:5123
# The base image also sets HTTP_PORTS=8080; clearing it stops ASP.NET warning at every start that
# ASPNETCORE_URLS overrides it.
ENV ASPNETCORE_HTTP_PORTS=
# Keeps the choices made on the page, the history of earlier sorts and when the last automatic sort
# ran, across container restarts.
ENV OABO_SETTINGS_PATH=/data/settings.json
# How it is installed decides what its messages advise, and how it says to update.
ENV OABO_EDITION=docker
EXPOSE 5123

# Only /data. Declaring /source and /destination as volumes would make Docker put an empty, hidden
# volume there whenever a mount is forgotten or mistyped: the folder would show as Found and a
# whole library could be copied where nobody can see it, and lost with the container. Left
# undeclared, a missing mount shows as "not found inside the container".
VOLUME ["/data"]

# Asked directly rather than through the entry point: it only reads, so it need not change user.
# Starting .NET costs a moment of CPU on a small NAS, hence once a minute after the first success.
HEALTHCHECK --interval=60s --timeout=10s --start-period=60s --start-interval=3s --retries=3 \
    CMD ["dotnet", "/app/ManagerApi.dll", "health"]

# With no arguments it serves the web page; "sort", "preview", "version" and "help" work too.
ENTRYPOINT ["book-organizer"]
