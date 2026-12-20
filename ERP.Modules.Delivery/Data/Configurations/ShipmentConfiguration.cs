using ERP.Modules.Delivery.Entities;
using ERP.Modules.Delivery.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ERP.Modules.Delivery.Data.Configurations;

public class ShipmentConfiguration : IEntityTypeConfiguration<Shipment>
{
    public void Configure(EntityTypeBuilder<Shipment> entity)
    {
        entity.Property(e => e.TrackingNumber)
            .HasMaxLength(100);

        entity.Property(e => e.ProviderShipmentId)
            .HasMaxLength(100);

        entity.Property(e => e.Status)
            .HasConversion<string>()
            .HasMaxLength(32)
            .HasDefaultValue(ShipmentStatus.Created);

        entity.Property(e => e.Cost)
            .HasPrecision(14, 2);

        entity.Property(e => e.Currency)
            .IsRequired()
            .HasMaxLength(3)
            .HasDefaultValue("UAH");

        entity.Property(e => e.CreatedAt)
            .HasColumnType("timestamp with time zone");

        entity.Property(e => e.UpdatedAt)
            .HasColumnType("timestamp with time zone");

        // One shipment per order: re-creating a ТТН must never duplicate the
        // row (idempotency requirement, Stage 28).
        entity.HasIndex(e => e.OrderId)
            .IsUnique();

        // Tracking numbers are only unique once the delivery service assigns
        // them; the index skips NULLs.
        entity.HasIndex(e => e.TrackingNumber)
            .IsUnique()
            .HasFilter("\"TrackingNumber\" IS NOT NULL");

        // List filters: status, provider, creation date.
        entity.HasIndex(e => e.Status);
        entity.HasIndex(e => e.ProviderId);
        entity.HasIndex(e => e.CreatedAt);

        // SyncAllPendingAsync scans the shipments still waiting for a carrier
        // answer, newest poll first.
        entity.HasIndex(e => new { e.Status, e.LastSyncedAt });

        // Same-schema parent; providers are only deactivated, so the FK never
        // needs to cascade (SupplierItem pattern).
        entity.HasOne(e => e.Provider)
            .WithMany()
            .HasForeignKey(e => e.ProviderId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
