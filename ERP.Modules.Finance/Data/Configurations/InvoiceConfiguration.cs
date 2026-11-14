using ERP.Modules.Finance.Entities;
using ERP.Modules.Finance.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ERP.Modules.Finance.Data.Configurations;

public class InvoiceConfiguration : IEntityTypeConfiguration<Invoice>
{
    public void Configure(EntityTypeBuilder<Invoice> entity)
    {
        entity.Property(e => e.Number)
            .IsRequired()
            .HasMaxLength(50);

        entity.Property(e => e.CustomerName)
            .HasMaxLength(200);

        entity.Property(e => e.CustomerInfo)
            .HasColumnType("jsonb");

        entity.Property(e => e.Currency)
            .IsRequired()
            .HasMaxLength(10);

        entity.Property(e => e.ExchangeRate)
            .HasPrecision(18, 6);

        entity.Property(e => e.Subtotal)
            .HasPrecision(14, 2);

        entity.Property(e => e.TotalAmount)
            .HasPrecision(14, 2);

        entity.Property(e => e.Status)
            .HasConversion<string>();

        entity.Property(e => e.IssuedAt)
            .HasColumnType("timestamp with time zone");

        entity.Property(e => e.DueAt)
            .HasColumnType("timestamp with time zone");

        entity.Property(e => e.PaidAt)
            .HasColumnType("timestamp with time zone");

        entity.Property(e => e.CreatedAt)
            .HasColumnType("timestamp with time zone");

        // Unique indexes: one invoice per order, unique invoice number.
        entity.HasIndex(e => e.OrderId)
            .IsUnique();
        entity.HasIndex(e => e.Number)
            .IsUnique();

        // Indexes for reports and status filtering.
        entity.HasIndex(e => e.Status);
        entity.HasIndex(e => e.IssuedAt);
        entity.HasIndex(e => e.OrderId);
    }
}
