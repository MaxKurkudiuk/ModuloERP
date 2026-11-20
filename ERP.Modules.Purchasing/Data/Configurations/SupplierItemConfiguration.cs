using ERP.Modules.Purchasing.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ERP.Modules.Purchasing.Data.Configurations;

public class SupplierItemConfiguration : IEntityTypeConfiguration<SupplierItem>
{
    public void Configure(EntityTypeBuilder<SupplierItem> entity)
    {
        entity.Property(e => e.UnitCost)
            .HasPrecision(14, 2);

        entity.Property(e => e.Currency)
            .IsRequired()
            .HasMaxLength(10);

        entity.Property(e => e.MinOrderQuantity)
            .HasDefaultValue(1);

        entity.Property(e => e.UpdatedAt)
            .HasColumnType("timestamp with time zone");

        // One current price per (supplier, item).
        entity.HasIndex(e => new { e.SupplierId, e.ItemId })
            .IsUnique();

        entity.HasIndex(e => e.ItemId);
        entity.HasIndex(e => e.IsActive);

        // Price-list rows are children of a supplier; suppliers are only
        // deactivated, so the FK never needs to cascade.
        entity.HasOne(e => e.Supplier)
            .WithMany()
            .HasForeignKey(e => e.SupplierId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
