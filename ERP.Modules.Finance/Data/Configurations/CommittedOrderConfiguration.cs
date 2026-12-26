using ERP.Modules.Finance.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ERP.Modules.Finance.Data.Configurations;

public class CommittedOrderConfiguration : IEntityTypeConfiguration<CommittedOrder>
{
    public void Configure(EntityTypeBuilder<CommittedOrder> entity)
    {
        // OrderId is the natural key from the OrderCommitted event — not an
        // identity column (ValueGeneratedNever keeps EF from expecting a
        // database-generated value).
        entity.HasKey(e => e.OrderId);
        entity.Property(e => e.OrderId).ValueGeneratedNever();

        entity.Property(e => e.CustomerName)
            .IsRequired()
            .HasMaxLength(200);

        entity.Property(e => e.CustomerInfo)
            .HasColumnType("jsonb");

        entity.Property(e => e.Subtotal)
            .HasPrecision(14, 2);

        entity.Property(e => e.TotalAmount)
            .HasPrecision(14, 2);

        entity.Property(e => e.CommittedAt)
            .HasColumnType("timestamp with time zone");

        entity.Property(e => e.CreatedAt)
            .HasColumnType("timestamp with time zone");

        // The line snapshot dies with the projection (Stage 31 Крок 2).
        entity.HasMany(e => e.Lines)
            .WithOne(l => l.CommittedOrder)
            .HasForeignKey(l => l.OrderId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}