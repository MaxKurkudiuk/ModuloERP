namespace ERP.Modules.Analytics.Projections;

// Stage 31 Крок 3: jobs carry the normalized projection payload (see
// ProjectionData) instead of a source key — the worker projects without
// touching any source schema, exactly like the live handlers/consumers and
// the journal replay.

/// <summary>Projects one item fact (ItemChanged).</summary>
public sealed record ProjectItemJob(ItemProjectionData Data) : ReadModelJob
{
    public override string ProjectionName => ProjectionNames.Items;
}

/// <summary>Projects one warehouse fact (WarehouseChanged; Deleted removes the read rows).</summary>
public sealed record ProjectWarehouseJob(WarehouseProjectionData Data) : ReadModelJob
{
    public override string ProjectionName => ProjectionNames.Warehouses;
}

/// <summary>Projects one stock-level fact (StockLevelChanged, absolute quantity).</summary>
public sealed record ProjectStockLevelJob(StockLevelProjectionData Data) : ReadModelJob
{
    public override string ProjectionName => ProjectionNames.StockLevels;
}

/// <summary>Projects one order fact (OrderCommitted).</summary>
public sealed record ProjectOrderJob(OrderProjectionData Data) : ReadModelJob
{
    public override string ProjectionName => ProjectionNames.Orders;
}

/// <summary>Applies one order-status fact (OrderStatusChanged / OrderCancelled).</summary>
public sealed record ProjectOrderStatusJob(OrderStatusProjectionData Data) : ReadModelJob
{
    public override string ProjectionName => ProjectionNames.Orders;
}

/// <summary>Projects one movement fact (StockMovementRecorded).</summary>
public sealed record ProjectMovementJob(MovementProjectionData Data) : ReadModelJob
{
    public override string ProjectionName => ProjectionNames.StockMovements;
}
