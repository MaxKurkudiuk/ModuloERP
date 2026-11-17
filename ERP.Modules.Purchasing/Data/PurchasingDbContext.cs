using ERP.Modules.Purchasing.Entities;
using Microsoft.EntityFrameworkCore;

namespace ERP.Modules.Purchasing.Data;

// Read/write context owning the `purchasing` schema (Stage 20).
// Cross-schema links (SupplierId/ItemId/WarehouseId) are logical only — no FK
// between schemas. Inventory is referenced read-only for validation/stock reads.
public class PurchasingDbContext(DbContextOptions<PurchasingDbContext> options) : DbContext(options)
{
    public DbSet<Supplier> Suppliers { get; set; }
    public DbSet<SupplierItem> SupplierItems { get; set; }
    public DbSet<PurchaseOrder> PurchaseOrders { get; set; }
    public DbSet<PurchaseOrderItem> PurchaseOrderItems { get; set; }
    public DbSet<ReorderRule> ReorderRules { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.HasDefaultSchema("purchasing");
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(PurchasingDbContext).Assembly);
    }
}
