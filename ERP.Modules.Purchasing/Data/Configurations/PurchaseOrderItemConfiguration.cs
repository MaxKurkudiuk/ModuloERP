using ERP.Modules.Purchasing.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ERP.Modules.Purchasing.Data.Configurations;

public class PurchaseOrderItemConfiguration : IEntityTypeConfiguration<PurchaseOrderItem>
{
    public void Configure(EntityTypeBuilder<PurchaseOrderItem> entity)
    {
        entity.Property(e => e.ItemCode)
            .IsRequired()
            .HasMaxLength(50);

        entity.Property(e => e.ItemName)
            .IsRequired()
            .HasMaxLength(200);

        entity.Property(e => e.UnitCost)
            .HasPrecision(14, 2);

        entity.Property(e => e.LineTotal)
            .HasPrecision(14, 2);

        // Lines belong to the order document: deleting a draft drops its lines.
        entity.HasOne(e => e.PurchaseOrder)
            .WithMany(o => o.Items)
            .HasForeignKey(e => e.PurchaseOrderId)
            .OnDelete(DeleteBehavior.Cascade);

        entity.HasIndex(e => e.ItemId);
    }
}
