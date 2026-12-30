using System.Reflection;
using ERP.Gateway.Configuration;
using Microsoft.AspNetCore.Authorization;

namespace ERP.ArchitectureTests;

/// <summary>
/// Stage 32 Крок 1: the YARP gateway carries no business logic or data access.
/// It must not reference any ERP module, Core, the API host, messaging
/// infrastructure or an ORM/data provider — routing, JWT validation and edge
/// policies only.
/// </summary>
public class GatewayBoundaryTests
{
    private static readonly Assembly GatewayAssembly =
        typeof(ERP.Gateway.Middleware.CorrelationIdMiddleware).Assembly;

    [Fact]
    public void Gateway_Has_No_Business_Or_Data_References()
    {
        string[] forbiddenPrefixes =
        [
            "ERP.Modules.",
            "ERP.Core",
            "ERP.API",
            "ERP.Contracts",
            "ERP.Messaging",
            "ERP.Services.",
            "MassTransit",
            "RabbitMQ",
            "Microsoft.EntityFrameworkCore",
            "Npgsql",
        ];

        var referenced = GatewayAssembly.GetReferencedAssemblies()
            .Select(assembly => assembly.Name ?? string.Empty)
            .ToArray();

        var offenders = referenced
            .Where(name => forbiddenPrefixes.Any(prefix =>
                name.StartsWith(prefix, StringComparison.Ordinal)))
            .ToArray();

        Assert.True(
            offenders.Length == 0,
            "ERP.Gateway must stay free of business/data references; found: " + string.Join(", ", offenders));
    }

    [Fact]
    public void Gateway_Csproj_Has_No_ProjectReferences()
    {
        var csprojPath = Path.Combine(FindRepoRoot(), "ERP.Gateway", "ERP.Gateway.csproj");
        Assert.True(File.Exists(csprojPath), $"Gateway csproj not found at {csprojPath}");

        var csproj = File.ReadAllText(csprojPath);
        Assert.DoesNotContain("<ProjectReference", csproj, StringComparison.Ordinal);
    }

    [Fact]
    public void Gateway_InventoryRolePolicies_Match_MonolithControllers()
    {
        var warehousesAuthorize = typeof(ERP.API.Controllers.WarehousesController)
            .GetCustomAttribute<AuthorizeAttribute>(inherit: true);
        var stocksAuthorize = typeof(ERP.API.Controllers.StocksController)
            .GetCustomAttribute<AuthorizeAttribute>(inherit: true);

        Assert.NotNull(warehousesAuthorize);
        Assert.NotNull(stocksAuthorize);
        Assert.Equal(GatewayPolicies.WarehouseRoles, warehousesAuthorize!.Roles);
        Assert.Equal(GatewayPolicies.StockRoles, stocksAuthorize!.Roles);
    }

    private static string FindRepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "ModuloERP.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Could not locate the repository root (ModuloERP.slnx).");
    }
}
