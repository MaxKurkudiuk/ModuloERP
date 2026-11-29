using ERP.Modules.Analytics.Entities;
using Microsoft.EntityFrameworkCore;

namespace ERP.Modules.Analytics.Data;

// Read-side context owning the `analytics` schema (Stage 22). It is the only
// context the dashboard/stock read endpoints touch after the migration; source
// data (core/inventory/sales) is read only by projectors, never by queries.
// Cross-schema links are logical ids — no FK between schemas.
public class AnalyticsDbContext(DbContextOptions<AnalyticsDbContext> options) : DbContext(options)
{
    public DbSet<ItemReadModel> ItemReadModels { get; set; }
    public DbSet<WarehouseReadModel> WarehouseReadModels { get; set; }
    public DbSet<StockLevelReadModel> StockLevelReadModels { get; set; }
    public DbSet<StockMovementReadModel> StockMovementReadModels { get; set; }
    public DbSet<OrderReadModel> OrderReadModels { get; set; }
    public DbSet<ProjectionCheckpoint> ProjectionCheckpoints { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.HasDefaultSchema("analytics");
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AnalyticsDbContext).Assembly);
    }
}
