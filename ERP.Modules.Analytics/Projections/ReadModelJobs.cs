namespace ERP.Modules.Analytics.Projections;

/// <summary>Rebuilds the item read model (upsert; <c>Deleted</c> removes the read row).</summary>
public sealed record ProjectItemJob(int ItemId, bool Deleted = false) : ReadModelJob
{
    public override string ProjectionName => ProjectionNames.Items;
}

/// <summary>Rebuilds the warehouse read model (upsert; <c>Deleted</c> removes the read rows).</summary>
public sealed record ProjectWarehouseJob(int WarehouseId, bool Deleted = false) : ReadModelJob
{
    public override string ProjectionName => ProjectionNames.Warehouses;
}

/// <summary>Rebuilds one stock-level read model row for a warehouse/item pair.</summary>
public sealed record ProjectStockLevelJob(int WarehouseId, int ItemId) : ReadModelJob
{
    public override string ProjectionName => ProjectionNames.StockLevels;
}

/// <summary>Rebuilds the order read model for a committed order.</summary>
public sealed record ProjectOrderJob(int OrderId) : ReadModelJob
{
    public override string ProjectionName => ProjectionNames.Orders;
}

/// <summary>Drains pending stock movements into the movements read model.</summary>
public sealed record ProjectMovementsJob : ReadModelJob
{
    public override string ProjectionName => ProjectionNames.StockMovements;
}
