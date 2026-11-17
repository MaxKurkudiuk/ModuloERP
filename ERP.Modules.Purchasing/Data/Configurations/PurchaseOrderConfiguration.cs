using ERP.Modules.Purchasing.Entities;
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

        entity.Property(e => e.Currency)
            .IsRequired()
            .HasMaxLength(10);

        entity.Property(e => e.Status)
            .HasConversion<string>();

        entity.Property(e => e.Subtotal)
            .HasPrecision(14, 2);

        entity.Property(e => e.TotalAmount)
            .HasPrecision(14, 2);

        entity.Property(e => e.CreatedAt)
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
    }
}
