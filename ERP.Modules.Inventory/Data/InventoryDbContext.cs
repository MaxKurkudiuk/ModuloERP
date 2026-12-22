using ERP.Modules.Inventory.Entities;
using MassTransit;
using Microsoft.EntityFrameworkCore;

namespace ERP.Modules.Inventory.Data;

/// <summary>
/// Database context for the Inventory module (warehouses, stocks).
/// Entity mappings live in <c>ERP.Modules.Inventory.Data.Configurations</c>.
/// </summary>
public class InventoryDbContext : DbContext
{
    public InventoryDbContext(DbContextOptions<InventoryDbContext> options)
        : base(options)
    {
    }

    public DbSet<Warehouse> Warehouses { get; set; }
    public DbSet<Stock> Stocks { get; set; }
    public DbSet<StockMovement> StockMovements { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.HasDefaultSchema("inventory");
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(InventoryDbContext).Assembly);

        // Stage 30 (Крок 4): MassTransit bus outbox entities in the inventory schema.
        modelBuilder.AddTransactionalOutboxEntities();
    }
}
