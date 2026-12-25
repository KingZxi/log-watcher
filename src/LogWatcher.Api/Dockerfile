# Build from the root of the repository: docker build -f src/LogWatcher.Api/Dockerfile .
FROM mcr.microsoft.com/dotnet/sdk:10.0-alpine AS build
WORKDIR /repo

# Restore on its own first, so that Docker only does it again when the packages change
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/LogWatcher.Core/LogWatcher.Core.csproj src/LogWatcher.Core/
COPY src/LogWatcher.Storage/LogWatcher.Storage.csproj src/LogWatcher.Storage/
COPY src/LogWatcher.Telemetry/LogWatcher.Telemetry.csproj src/LogWatcher.Telemetry/
COPY src/LogWatcher.Api/LogWatcher.Api.csproj src/LogWatcher.Api/
RUN dotnet restore src/LogWatcher.Api

COPY src/ src/
RUN dotnet publish src/LogWatcher.Api -c Release --no-restore -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine
WORKDIR /app
COPY --from=build /app .

# For the log files, if LogDirectory is set to it, and for keys that are written with keys add --to.
# A volume that's mounted here gets the same owner.
RUN install -d -o $APP_UID /logs /keys

# The user without root rights that comes with the image
USER $APP_UID

EXPOSE 8080
ENTRYPOINT ["dotnet", "LogWatcher.Api.dll"]
