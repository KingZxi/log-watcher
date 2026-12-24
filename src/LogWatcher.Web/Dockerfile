# Build from the root of the repository: docker build -f src/LogWatcher.Web/Dockerfile .
FROM mcr.microsoft.com/dotnet/sdk:10.0-alpine AS build
WORKDIR /repo

# Restore on its own first, so that Docker only does it again when the packages change
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/LogWatcher.Core/LogWatcher.Core.csproj src/LogWatcher.Core/
COPY src/LogWatcher.Storage/LogWatcher.Storage.csproj src/LogWatcher.Storage/
COPY src/LogWatcher.Telemetry/LogWatcher.Telemetry.csproj src/LogWatcher.Telemetry/
COPY src/LogWatcher.Web/LogWatcher.Web.csproj src/LogWatcher.Web/
RUN dotnet restore src/LogWatcher.Web

COPY src/ src/
RUN dotnet publish src/LogWatcher.Web -c Release --no-restore -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine
WORKDIR /app
COPY --from=build /app .

# This image has no time zones, and the page shows times in the one that TZ is set to
COPY --from=build /usr/share/zoneinfo /usr/share/zoneinfo

# For the log files, if LogDirectory is set to it. A volume that's mounted here gets the same owner.
RUN install -d -o $APP_UID /logs

# The user without root rights that comes with the image
USER $APP_UID

EXPOSE 8080
ENTRYPOINT ["dotnet", "LogWatcher.Web.dll"]
