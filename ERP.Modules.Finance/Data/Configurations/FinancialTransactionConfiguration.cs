using ERP.Modules.Finance.Entities;
using ERP.Modules.Finance.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ERP.Modules.Finance.Data.Configurations;

public class FinancialTransactionConfiguration : IEntityTypeConfiguration<FinancialTransaction>
{
    public void Configure(EntityTypeBuilder<FinancialTransaction> entity)
    {
        entity.Property(e => e.Type)
            .HasConversion<string>();

        entity.Property(e => e.Category)
            .HasConversion<string>();

        entity.Property(e => e.Amount)
            .HasPrecision(14, 2);

        entity.Property(e => e.Currency)
            .IsRequired()
            .HasMaxLength(10);

        entity.Property(e => e.ExchangeRate)
            .HasPrecision(18, 6);

        entity.Property(e => e.AmountBase)
            .HasPrecision(14, 2);

        entity.Property(e => e.OccurredAt)
            .HasColumnType("timestamp with time zone");

        entity.Property(e => e.Description)
            .HasMaxLength(500);

        entity.Property(e => e.SourceKey)
            .HasMaxLength(256);

        entity.Property(e => e.CreatedBy)
            .HasMaxLength(256);

        entity.Property(e => e.CreatedAt)
            .HasColumnType("timestamp with time zone");

        // Journal: append-only, no DELETE.
        entity.HasIndex(e => e.Type);
        entity.HasIndex(e => e.Category);
        entity.HasIndex(e => e.OccurredAt);
        entity.HasIndex(e => e.InvoiceId);

        // Idempotency: unique SourceKey when not null.
        entity.HasIndex(e => e.SourceKey)
            .IsUnique()
            .HasFilter("\"SourceKey\" IS NOT NULL");
    }
}
