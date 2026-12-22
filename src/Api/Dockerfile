# syntax=docker/dockerfile:1
# Build context is the repository root: docker build -f src/Api/Dockerfile .

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /repo

# Restore first so the layer is cached until a project file or package version changes. Locked: the image gets exactly the
# packages of the committed packages.lock.json files, or it is not built (how to change one: Directory.Packages.props).
COPY global.json Directory.Build.props Directory.Build.targets Directory.Packages.props ./
COPY src/Domain/Preppa.Domain.csproj src/Domain/packages.lock.json src/Domain/
COPY src/Infrastructure/Preppa.Infrastructure.csproj src/Infrastructure/packages.lock.json src/Infrastructure/
COPY src/Api/Preppa.Api.csproj src/Api/packages.lock.json src/Api/
RUN dotnet restore src/Api/Preppa.Api.csproj --locked-mode

COPY src/ src/
RUN dotnet publish src/Api/Preppa.Api.csproj \
    --configuration Release \
    --no-restore \
    --output /app \
    -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime

# curl: the container health check. NightlyBackup and the deploy's `backup` command (SPEC "Production deploy"):
# pg_dump of the server's major version (18, from the PostgreSQL apt repository: Ubuntu's own is older), age (the
# owner's public key encrypts each dump), rsync and ssh (the optional copy to the second location).
RUN apt-get update \
    && apt-get install --yes --no-install-recommends curl ca-certificates \
    && install -d /usr/share/postgresql-common/pgdg \
    && curl --fail --silent --show-error --location -o /usr/share/postgresql-common/pgdg/apt.postgresql.org.asc \
        https://www.postgresql.org/media/keys/ACCC4CF8.asc \
    && . /etc/os-release \
    && echo "deb [signed-by=/usr/share/postgresql-common/pgdg/apt.postgresql.org.asc] https://apt.postgresql.org/pub/repos/apt ${VERSION_CODENAME}-pgdg main" \
        > /etc/apt/sources.list.d/pgdg.list \
    && apt-get update \
    && apt-get install --yes --no-install-recommends postgresql-client-18 age rsync openssh-client \
    && rm -rf /var/lib/apt/lists/* \
    && pg_dump --version | grep -q ' 18\.' \
    && age --version

# The production deploy bundle (compose file, update.sh, ssh-deploy.sh): update.sh extracts it per release.
COPY deploy/prod/ /deploy/

WORKDIR /app
COPY --from=build /app ./

# Non-root user provided by the base image (UID 1654).
USER $APP_UID

# The Release build must convert a photo in this runtime image (SkiaSharp native library); the build fails otherwise.
RUN ["dotnet", "Preppa.Api.dll", "check-images"]
EXPOSE 8080
ENV ASPNETCORE_HTTP_PORTS=8080

HEALTHCHECK --interval=10s --timeout=3s --start-period=15s --retries=5 \
    CMD ["curl", "--fail", "--silent", "--show-error", "http://localhost:8080/health"]

ENTRYPOINT ["dotnet", "Preppa.Api.dll"]
