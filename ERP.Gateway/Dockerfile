# Stage 32 Крок 1: minimal gateway image (ERP.Gateway has no project
# references, so the restore cache layer only needs its own csproj).
# Build context is the repo root; .dockerignore trims it.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY ERP.Gateway/ERP.Gateway.csproj ERP.Gateway/
RUN dotnet restore ERP.Gateway/ERP.Gateway.csproj

COPY ERP.Gateway/ ERP.Gateway/
RUN dotnet publish ERP.Gateway/ERP.Gateway.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app/publish .
EXPOSE 8080
ENTRYPOINT ["dotnet", "ERP.Gateway.dll"]
