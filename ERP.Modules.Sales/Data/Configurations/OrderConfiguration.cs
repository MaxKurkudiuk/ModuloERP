using ERP.Modules.Sales.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ERP.Modules.Sales.Data.Configurations;

public class OrderConfiguration : IEntityTypeConfiguration<Order>
{
    public void Configure(EntityTypeBuilder<Order> entity)
    {
        // Stage 21: the jsonb CustomerInfo blob is gone. CustomerId is a plain
        // cross-schema reference to crm."Customers" (no FK); the name/phone
        // snapshots keep historical orders readable if the profile changes.
        entity.Property(e => e.CustomerName)
            .IsRequired()
            .HasMaxLength(200);

        entity.Property(e => e.CustomerPhone)
            .IsRequired()
            .HasMaxLength(32);

        entity.Property(e => e.Subtotal)
            .HasPrecision(10, 2);

        entity.Property(e => e.DiscountPercent)
            .HasPrecision(10, 2);

        entity.Property(e => e.DiscountAmount)
            .HasPrecision(10, 2);

        entity.Property(e => e.PointsDiscountAmount)
            .HasPrecision(10, 2);

        entity.Property(e => e.Status)
            .HasConversion<string>()
            .HasMaxLength(32);

        entity.Property(e => e.PaymentStatus)
            .HasConversion<string>()
            .HasMaxLength(32)
            .HasDefaultValue(PaymentStatus.Unpaid);

        entity.Property(e => e.TotalAmount)
            .HasPrecision(10, 2);

        // Stage 28: delivery tracking fields, written by ERP.Modules.Delivery
        // when a ТТН is created or synced. ShippingProviderId is a plain
        // cross-schema int (delivery."DeliveryProviders") - no FK.
        entity.Property(e => e.TrackingNumber)
            .HasMaxLength(100);

        entity.Property(e => e.DeliveryCost)
            .HasPrecision(14, 2);

        entity.Property(e => e.DeliveryStatus)
            .HasConversion<string>()
            .HasMaxLength(32)
            .HasDefaultValue(DeliveryStatus.None);

        // Order history per customer (customer card) and the global list sort.
        entity.HasIndex(e => e.CustomerId);
        entity.HasIndex(e => e.CreatedAt);

        entity.HasMany(e => e.Items)
            .WithOne(i => i.Order)
            .HasForeignKey(i => i.OrderId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
