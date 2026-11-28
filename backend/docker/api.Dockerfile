FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish src/Apm.Api/Apm.Api.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
RUN apt-get update && apt-get install -y --no-install-recommends curl && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app .
# modules.json is read at runtime from Modules:ConfigPath (default config/modules.json); publish does not include it.
COPY --from=build /src/config/modules.json /app/config/modules.json
USER $APP_UID
ENTRYPOINT ["dotnet", "Apm.Api.dll"]
