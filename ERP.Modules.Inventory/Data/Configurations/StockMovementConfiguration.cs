using ERP.Modules.Inventory.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ERP.Modules.Inventory.Data.Configurations;

public class StockMovementConfiguration : IEntityTypeConfiguration<StockMovement>
{
    public void Configure(EntityTypeBuilder<StockMovement> entity)
    {
        entity.Property(e => e.CreatedBy)
            .HasMaxLength(256);

        entity.Property(e => e.Reference)
            .HasMaxLength(100);

        // Idempotency guard for external documents (Stage 20): one movement per
        // item per referenced document. Manual movements keep Reference = NULL.
        entity.HasIndex(e => new { e.Reference, e.ItemId })
            .IsUnique()
            .HasFilter("\"Reference\" IS NOT NULL");

        // Audit log: movements survive warehouse deletion, so no cascade.
        entity.HasOne(e => e.SourceWarehouse)
            .WithMany()
            .HasForeignKey(e => e.SourceWarehouseId)
            .OnDelete(DeleteBehavior.Restrict);

        entity.HasOne(e => e.TargetWarehouse)
            .WithMany()
            .HasForeignKey(e => e.TargetWarehouseId)
            .OnDelete(DeleteBehavior.Restrict);

        // Journal filters (step 15.3): history per warehouse + date/type filters.
        entity.HasIndex(e => e.SourceWarehouseId);
        entity.HasIndex(e => e.TargetWarehouseId);
        entity.HasIndex(e => e.CreatedAt);
        entity.HasIndex(e => e.Type);
    }
}
