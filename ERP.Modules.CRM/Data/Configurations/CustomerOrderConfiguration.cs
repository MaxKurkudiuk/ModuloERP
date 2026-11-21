using ERP.Modules.CRM.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ERP.Modules.CRM.Data.Configurations;

public class CustomerOrderConfiguration : IEntityTypeConfiguration<CustomerOrder>
{
    public void Configure(EntityTypeBuilder<CustomerOrder> entity)
    {
        entity.Property(e => e.TotalAmount)
            .HasPrecision(14, 2);

        entity.Property(e => e.Status)
            .HasConversion<string>()
            .HasMaxLength(20);

        entity.Property(e => e.OrderedAt)
            .HasColumnType("timestamp with time zone");

        entity.Property(e => e.RevenueAt)
            .HasColumnType("timestamp with time zone");

        entity.Property(e => e.CancelledAt)
            .HasColumnType("timestamp with time zone");

        entity.Property(e => e.CreatedAt)
            .HasColumnType("timestamp with time zone");

        entity.Property(e => e.UpdatedAt)
            .HasColumnType("timestamp with time zone");

        // One projection row per sales order — makes event handling idempotent.
        entity.HasIndex(e => e.OrderId)
            .IsUnique();

        // Metrics: revenue per customer over a period.
        entity.HasIndex(e => new { e.CustomerId, e.RevenueAt });

        entity.HasOne(e => e.Customer)
            .WithMany(e => e.Orders)
            .HasForeignKey(e => e.CustomerId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
