# The images of the production setup. Build them through ./atlas (see README.md here).
# Compiling runs on the builder's own processor and the result is portable, so amd64 and arm64 servers both work.

FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS dotnet
WORKDIR /source
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
COPY .editorconfig Directory.Build.props Directory.Packages.props global.json ./
COPY src src
# One at a time (-m:1), so that a small server can do it as well.
RUN --mount=type=cache,target=/root/.nuget/packages \
    dotnet publish src/Atlas.Api -c Release -o /out/api -m:1 -p:UseAppHost=false \
 && dotnet publish src/Atlas.MigrationService -c Release -o /out/migrations -m:1 -p:UseAppHost=false
# Libraries for Windows, macOS and other systems are most of the size, and never used here.
RUN find /out/*/runtimes -mindepth 1 -maxdepth 1 ! -name unix ! -name linux ! -name linux-x64 ! -name linux-arm64 -exec rm -r {} +

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS api
WORKDIR /app
COPY --from=dotnet /out/api .
# A new volume takes over the owner of this folder.
RUN mkdir -p /files && chown app:app /files
USER app
EXPOSE 8080
ENTRYPOINT ["dotnet", "Atlas.Api.dll"]

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS migrations
WORKDIR /app
COPY --from=dotnet /out/migrations .
USER app
ENTRYPOINT ["dotnet", "Atlas.MigrationService.dll"]

FROM --platform=$BUILDPLATFORM node:24-alpine AS node
WORKDIR /source
COPY frontend/atlas-web/package.json frontend/atlas-web/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY frontend/atlas-web .
RUN npm run build && find dist -name '*.map' -delete

# Caddy as released, compiled here with the newest Go and libraries (caddy/main.go says why). go.sum fixes every byte.
FROM --platform=$BUILDPLATFORM golang:1.27.5-alpine AS caddy
ARG TARGETOS TARGETARCH
WORKDIR /source
COPY infrastructure/production/caddy .
RUN --mount=type=cache,target=/go/pkg/mod --mount=type=cache,target=/root/.cache/go-build \
    CGO_ENABLED=0 GOOS=$TARGETOS GOARCH=$TARGETARCH go build -p 2 -trimpath -ldflags "-s -w" -o /caddy .

FROM alpine:3.24 AS web
# A new week runs this again; otherwise Docker would reuse the first result for ever.
ARG UPDATES
RUN echo "$UPDATES" && apk upgrade --no-cache && apk add --no-cache ca-certificates mailcap
ENV XDG_CONFIG_HOME=/config XDG_DATA_HOME=/data
WORKDIR /srv
CMD ["caddy", "run", "--config", "/etc/caddy/Caddyfile", "--adapter", "caddyfile"]
COPY --from=caddy /caddy /usr/bin/caddy
COPY infrastructure/production/Caddyfile /etc/caddy/Caddyfile
COPY --from=node /source/dist /srv

# Has the same pg_dump version as the database, and age to encrypt.
FROM postgres:18-trixie AS backup
ARG UPDATES
RUN echo "$UPDATES" && apt-get update && apt-get upgrade -y && apt-get install -y --no-install-recommends age && rm -rf /var/lib/apt/lists/* \
 # Changes the user when a database starts. Unused here, and built with an old Go.
 && rm /usr/local/bin/gosu
COPY infrastructure/production/backup.sh /usr/local/bin/backup
RUN chmod +x /usr/local/bin/backup
ENTRYPOINT ["backup"]
CMD ["loop"]
