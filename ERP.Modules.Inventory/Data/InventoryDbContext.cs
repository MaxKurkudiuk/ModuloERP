using Microsoft.EntityFrameworkCore;

namespace ERP.Modules.Inventory.Data;

/// <summary>
/// Database context for the Inventory module (warehouses, stocks).
/// Entities will be added in the Inventory module stage.
/// </summary>
public class InventoryDbContext : DbContext
{
    public InventoryDbContext(DbContextOptions<InventoryDbContext> options)
        : base(options)
    {
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.HasDefaultSchema("inventory");
    }
}
