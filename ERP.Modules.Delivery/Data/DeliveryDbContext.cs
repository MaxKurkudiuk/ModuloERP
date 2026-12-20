using ERP.Modules.Delivery.Entities;
using Microsoft.EntityFrameworkCore;

namespace ERP.Modules.Delivery.Data;

// Read/write context owning the `delivery` schema (Stage 28).
// Cross-schema links (Shipment.OrderId -> sales."Orders") are logical only -
// no FK between schemas. Sales is referenced read-only: step 2 validates
// orders and writes the tracking fields back through it.
public class DeliveryDbContext(DbContextOptions<DeliveryDbContext> options) : DbContext(options)
{
    public DbSet<DeliveryProvider> DeliveryProviders { get; set; }
    public DbSet<Shipment> Shipments { get; set; }
    public DbSet<ShipmentTracking> ShipmentTrackings { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.HasDefaultSchema("delivery");
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(DeliveryDbContext).Assembly);
    }
}
