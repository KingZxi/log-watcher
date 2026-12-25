# Build from the root of the repository: docker build -f tools/loggen/Dockerfile .
FROM mcr.microsoft.com/dotnet/sdk:10.0-alpine AS build
WORKDIR /repo

# Restore on its own first, so that Docker only does it again when the packages change
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY tools/loggen/LogGen.csproj tools/loggen/
RUN dotnet restore tools/loggen

COPY tools/loggen/ tools/loggen/
RUN dotnet publish tools/loggen -c Release --no-restore -o /app

FROM mcr.microsoft.com/dotnet/runtime:10.0-alpine
WORKDIR /app
COPY --from=build /app .

# For --file. A volume that's mounted here gets the same owner.
RUN install -d -o $APP_UID /logs
USER $APP_UID

ENTRYPOINT ["dotnet", "LogGen.dll"]
