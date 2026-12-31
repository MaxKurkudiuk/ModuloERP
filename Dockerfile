# Stage 29 (Крок 4): API container image — multi-stage SDK build → ASP.NET
# runtime (the plan pins the runtime base to mcr.microsoft.com/dotnet/aspnet:10.0).
# Build context is the repo root; .dockerignore trims it.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Restore cache layer: project files first (the layout mirrors the repo
# because projects reference each other by relative paths).
COPY ERP.Core/ERP.Core.csproj ERP.Core/
COPY ERP.Contracts/ERP.Contracts.csproj ERP.Contracts/
COPY ERP.Messaging/ERP.Messaging.csproj ERP.Messaging/
COPY ERP.API/ERP.API.csproj ERP.API/
COPY ERP.Gateway/ERP.Gateway.csproj ERP.Gateway/
COPY ERP.Services.Inventory/ERP.Services.Inventory.csproj ERP.Services.Inventory/
COPY ERP.Modules.Inventory/ERP.Modules.Inventory.csproj ERP.Modules.Inventory/
COPY ERP.Modules.Sales/ERP.Modules.Sales.csproj ERP.Modules.Sales/
COPY ERP.Modules.CRM/ERP.Modules.CRM.csproj ERP.Modules.CRM/
COPY ERP.Modules.Finance/ERP.Modules.Finance.csproj ERP.Modules.Finance/
COPY ERP.Modules.Purchasing/ERP.Modules.Purchasing.csproj ERP.Modules.Purchasing/
COPY ERP.Modules.Delivery/ERP.Modules.Delivery.csproj ERP.Modules.Delivery/
COPY ERP.Modules.Analytics/ERP.Modules.Analytics.csproj ERP.Modules.Analytics/
RUN dotnet restore ERP.API/ERP.API.csproj

COPY . .
RUN dotnet publish ERP.API/ERP.API.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app/publish .
# The aspnet image listens on 8080 by default (ASPNETCORE_HTTP_PORTS);
# docker-compose publishes it on a dedicated host port (5010).
EXPOSE 8080
ENTRYPOINT ["dotnet", "ERP.API.dll"]
