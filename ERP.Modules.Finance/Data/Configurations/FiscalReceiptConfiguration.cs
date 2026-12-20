using ERP.Modules.Finance.Entities;
using ERP.Modules.Finance.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ERP.Modules.Finance.Data.Configurations;

public class FiscalReceiptConfiguration : IEntityTypeConfiguration<FiscalReceipt>
{
    public void Configure(EntityTypeBuilder<FiscalReceipt> entity)
    {
        entity.Property(e => e.Provider)
            .HasConversion<string>()
            .HasMaxLength(32);

        entity.Property(e => e.ReceiptNumber)
            .HasMaxLength(100);

        entity.Property(e => e.FiscalSign)
            .HasMaxLength(200);

        entity.Property(e => e.Amount)
            .HasPrecision(14, 2);

        entity.Property(e => e.Status)
            .HasConversion<string>()
            .HasMaxLength(32)
            .HasDefaultValue(FiscalReceiptStatus.Sent);

        entity.Property(e => e.ErrorMessage)
            .HasMaxLength(2000);

        entity.Property(e => e.SentAt)
            .HasColumnType("timestamp with time zone");

        entity.Property(e => e.UpdatedAt)
            .HasColumnType("timestamp with time zone");

        // One fiscal receipt per order: a replayed event or a duplicate trigger
        // must never create a second fiscal document (Stage 28 idempotency).
        entity.HasIndex(e => e.OrderId)
            .IsUnique();

        // List filters: status and issue date.
        entity.HasIndex(e => e.Status);
        entity.HasIndex(e => e.SentAt);
    }
}
