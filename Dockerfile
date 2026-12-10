# Build stage: restore first (cached while project files do not change), then publish.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY Directory.Build.props Directory.Packages.props ./
COPY src/OutboxSaga.Core/OutboxSaga.Core.csproj src/OutboxSaga.Core/
COPY src/OutboxSaga.Infrastructure/OutboxSaga.Infrastructure.csproj src/OutboxSaga.Infrastructure/
COPY src/OutboxSaga.Api/OutboxSaga.Api.csproj src/OutboxSaga.Api/
RUN dotnet restore src/OutboxSaga.Api/OutboxSaga.Api.csproj

COPY src/ src/
RUN dotnet publish src/OutboxSaga.Api/OutboxSaga.Api.csproj --configuration Release --output /app --no-restore

# Runtime stage: ASP.NET Core runtime only, running as the non-root user that ships with the image.
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app ./

ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID

ENTRYPOINT ["dotnet", "OutboxSaga.Api.dll"]
