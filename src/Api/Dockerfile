# syntax=docker/dockerfile:1
# Build context is the repository root: docker build -f src/Api/Dockerfile .

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /repo

# Restore first so the layer is cached until a project file or package version changes.
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/Domain/Oshpazim.Domain.csproj src/Domain/
COPY src/Infrastructure/Oshpazim.Infrastructure.csproj src/Infrastructure/
COPY src/Api/Oshpazim.Api.csproj src/Api/
RUN dotnet restore src/Api/Oshpazim.Api.csproj

COPY src/ src/
RUN dotnet publish src/Api/Oshpazim.Api.csproj \
    --configuration Release \
    --no-restore \
    --output /app \
    -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime

# curl is used only by the container health check.
RUN apt-get update \
    && apt-get install --yes --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*

WORKDIR /app
COPY --from=build /app ./

# Non-root user provided by the base image (UID 1654).
USER $APP_UID

# The Release build must convert a photo in this runtime image (SkiaSharp native library); the build fails otherwise.
RUN ["dotnet", "Oshpazim.Api.dll", "check-images"]
EXPOSE 8080
ENV ASPNETCORE_HTTP_PORTS=8080

HEALTHCHECK --interval=10s --timeout=3s --start-period=15s --retries=5 \
    CMD ["curl", "--fail", "--silent", "--show-error", "http://localhost:8080/health"]

ENTRYPOINT ["dotnet", "Oshpazim.Api.dll"]
