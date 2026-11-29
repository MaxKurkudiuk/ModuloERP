using ERP.Modules.Analytics.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ERP.Modules.Analytics.Data.Configurations;

public class OrderReadModelConfiguration : IEntityTypeConfiguration<OrderReadModel>
{
    public void Configure(EntityTypeBuilder<OrderReadModel> entity)
    {
        entity.ToTable("OrderReadModels");
        entity.HasKey(e => e.OrderId);

        entity.Property(e => e.OrderId).ValueGeneratedNever();

        entity.Property(e => e.CustomerName).IsRequired().HasMaxLength(200);
        entity.Property(e => e.CustomerPhone).IsRequired().HasMaxLength(32);

        entity.Property(e => e.Status)
            .HasConversion<string>()
            .HasMaxLength(20);

        entity.Property(e => e.WarehouseName).IsRequired().HasMaxLength(200);
        entity.Property(e => e.TotalAmount).HasPrecision(14, 2);

        entity.Property(e => e.CreatedAt).HasColumnType("timestamp with time zone");
        entity.Property(e => e.UpdatedAt).HasColumnType("timestamp with time zone");

        // Dashboard filters (active this month) and customer-card lookups.
        entity.HasIndex(e => new { e.Status, e.CreatedAt });
        entity.HasIndex(e => e.CreatedAt);
        entity.HasIndex(e => e.CustomerId);
    }
}
