using ERP.Modules.Purchasing.Entities;
using ERP.Modules.Purchasing.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ERP.Modules.Purchasing.Data.Configurations;

public class PurchaseOrderConfiguration : IEntityTypeConfiguration<PurchaseOrder>
{
    public void Configure(EntityTypeBuilder<PurchaseOrder> entity)
    {
        entity.Property(e => e.Number)
            .IsRequired()
            .HasMaxLength(20);

        entity.Property(e => e.SupplierName)
            .IsRequired()
            .HasMaxLength(200);

        entity.Property(e => e.Currency)
            .IsRequired()
            .HasMaxLength(10);

        entity.Property(e => e.Status)
            .HasConversion<string>()
            .HasMaxLength(20);

        entity.Property(e => e.Source)
            .HasConversion<string>()
            .HasMaxLength(20)
            .HasDefaultValue(PurchaseOrderSource.Manual);

        entity.Property(e => e.Subtotal)
            .HasPrecision(14, 2);

        entity.Property(e => e.TotalAmount)
            .HasPrecision(14, 2);

        entity.Property(e => e.ExpectedDeliveryDate)
            .HasColumnType("date");

        entity.Property(e => e.Notes)
            .HasMaxLength(1000);

        entity.Property(e => e.CreatedBy)
            .IsRequired()
            .HasMaxLength(256);

        entity.Property(e => e.CreatedAt)
            .HasColumnType("timestamp with time zone");

        entity.Property(e => e.OrderedAt)
            .HasColumnType("timestamp with time zone");

        entity.Property(e => e.ReceivedAt)
            .HasColumnType("timestamp with time zone");

        entity.Property(e => e.CancelledAt)
            .HasColumnType("timestamp with time zone");

        entity.HasIndex(e => e.Number)
            .IsUnique();

        // List filters: status, supplier, warehouse, period, and the
        // "open orders for (supplier, warehouse)" lookup used by auto-reorder.
        entity.HasIndex(e => e.Status);
        entity.HasIndex(e => e.SupplierId);
        entity.HasIndex(e => e.WarehouseId);
        entity.HasIndex(e => e.CreatedAt);
        entity.HasIndex(e => new { e.SupplierId, e.Status });
        entity.HasIndex(e => new { e.WarehouseId, e.Status });
    }
}
