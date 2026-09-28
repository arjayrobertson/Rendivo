# Build context: repository root.  docker build -f src/Rendivo.Api/Dockerfile .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /repo

# Restore first so the package layer is cached until a project file changes.
COPY global.json nuget.config Directory.Build.props Directory.Packages.props ./
COPY src/Rendivo.Domain/Rendivo.Domain.csproj src/Rendivo.Domain/
COPY src/Rendivo.Application/Rendivo.Application.csproj src/Rendivo.Application/
COPY src/Rendivo.Infrastructure/Rendivo.Infrastructure.csproj src/Rendivo.Infrastructure/
COPY src/Rendivo.Api/Rendivo.Api.csproj src/Rendivo.Api/
RUN dotnet restore src/Rendivo.Api/Rendivo.Api.csproj

COPY src/ src/
RUN dotnet publish src/Rendivo.Api/Rendivo.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "Rendivo.Api.dll"]
