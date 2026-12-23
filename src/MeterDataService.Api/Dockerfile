# Build context is the repository root, because the build reads Directory.Build.props from the root and from src/.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /repo

# Project files first so the restore layer is cached until a dependency changes.
COPY Directory.Build.props .editorconfig ./
COPY src/Directory.Build.props src/
COPY src/MeterDataService.Domain/MeterDataService.Domain.csproj src/MeterDataService.Domain/
COPY src/MeterDataService.Application/MeterDataService.Application.csproj src/MeterDataService.Application/
COPY src/MeterDataService.Infrastructure/MeterDataService.Infrastructure.csproj src/MeterDataService.Infrastructure/
COPY src/MeterDataService.Api/MeterDataService.Api.csproj src/MeterDataService.Api/
RUN dotnet restore src/MeterDataService.Api/MeterDataService.Api.csproj

COPY src/ src/
RUN dotnet publish src/MeterDataService.Api/MeterDataService.Api.csproj \
    -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app ./
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "MeterDataService.Api.dll"]
