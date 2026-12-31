namespace ERP.Gateway.Configuration;

/// <summary>
/// Policy names shared by the gateway pipeline and the YARP route config
/// (AuthorizationPolicy / RateLimiterPolicy route keys in appsettings.json).
/// Inventory role sets mirror the monolith controller attributes until each
/// service owns its RBAC; the parity test in ERP.ArchitectureTests fails if
/// the controller attributes and these constants drift apart.
/// </summary>
public static class GatewayPolicies
{
    public const string Cors = "Frontend";

    /// <summary>YARP's reserved route value for endpoints that allow anonymous callers.</summary>
    public const string Anonymous = "Anonymous";

    public const string Authenticated = "GatewayAuthenticated";

    public const string InventoryWarehouses = "GatewayInventoryWarehouses";

    public const string InventoryStocks = "GatewayInventoryStocks";

    public const string WarehouseRoles = "Admin,Manager";

    public const string StockRoles = "Admin,Manager,WarehouseWorker";

    public const string RateLimitApi = "api";

    public const string RateLimitOrdersPost = "orders-write";

    public const string RateLimitAuth = "auth";

    public const string InventoryCluster = "inventory";

    public const string MonolithCluster = "monolith";

    public const string InventoryEnabledKey = "Gateway:Routes:inventory:Enabled";
}
