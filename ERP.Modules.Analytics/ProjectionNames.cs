namespace ERP.Modules.Analytics;

/// <summary>
/// Stable projection names used by checkpoints, the status endpoint and
/// rebuild/reconcile (Stage 22). Keep in sync with the seeded
/// <c>analytics."ProjectionCheckpoints"</c> rows.
/// </summary>
public static class ProjectionNames
{
    public const string Items = "Items";
    public const string Warehouses = "Warehouses";
    public const string StockLevels = "StockLevels";
    public const string StockMovements = "StockMovements";
    public const string Orders = "Orders";

    public static IReadOnlyList<string> All { get; } =
        [Items, Warehouses, StockLevels, StockMovements, Orders];
}
