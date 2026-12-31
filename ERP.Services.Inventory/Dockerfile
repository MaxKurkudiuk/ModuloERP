# Stage 32 Крок 2: extracted Inventory service image — multi-stage SDK build →
# ASP.NET runtime. Build context is the repo root; .dockerignore trims it.
# The service references ERP.Modules.Inventory / ERP.Contracts / ERP.Messaging
# (and transitively ERP.Core), so the restore layer copies those csproj files.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY ERP.Core/ERP.Core.csproj ERP.Core/
COPY ERP.Contracts/ERP.Contracts.csproj ERP.Contracts/
COPY ERP.Messaging/ERP.Messaging.csproj ERP.Messaging/
COPY ERP.Modules.Inventory/ERP.Modules.Inventory.csproj ERP.Modules.Inventory/
COPY ERP.Services.Inventory/ERP.Services.Inventory.csproj ERP.Services.Inventory/
RUN dotnet restore ERP.Services.Inventory/ERP.Services.Inventory.csproj

COPY . .
RUN dotnet publish ERP.Services.Inventory/ERP.Services.Inventory.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app/publish .
# The aspnet image listens on 8080 by default (ASPNETCORE_HTTP_PORTS).
EXPOSE 8080
ENTRYPOINT ["dotnet", "ERP.Services.Inventory.dll"]