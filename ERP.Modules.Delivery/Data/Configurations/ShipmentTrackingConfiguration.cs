using ERP.Modules.Delivery.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ERP.Modules.Delivery.Data.Configurations;

public class ShipmentTrackingConfiguration : IEntityTypeConfiguration<ShipmentTracking>
{
    public void Configure(EntityTypeBuilder<ShipmentTracking> entity)
    {
        entity.Property(e => e.Status)
            .HasConversion<string>()
            .HasMaxLength(32);

        entity.Property(e => e.StatusDescription)
            .HasMaxLength(500);

        entity.Property(e => e.City)
            .HasMaxLength(100);

        entity.Property(e => e.Warehouse)
            .HasMaxLength(200);

        entity.Property(e => e.OccurredAt)
            .HasColumnType("timestamp with time zone");

        entity.Property(e => e.CreatedAt)
            .HasColumnType("timestamp with time zone");

        // History is read per shipment, newest first.
        entity.HasIndex(e => new { e.ShipmentId, e.OccurredAt });

        // Append-only children of a shipment; deleting a shipment removes its
        // history (OrderItem cascade pattern).
        entity.HasOne(e => e.Shipment)
            .WithMany()
            .HasForeignKey(e => e.ShipmentId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
