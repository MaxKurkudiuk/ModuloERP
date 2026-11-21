using ERP.Modules.CRM.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ERP.Modules.CRM.Data.Configurations;

public class LoyaltyTransactionConfiguration : IEntityTypeConfiguration<LoyaltyTransaction>
{
    public void Configure(EntityTypeBuilder<LoyaltyTransaction> entity)
    {
        entity.Property(e => e.Type)
            .HasConversion<string>()
            .HasMaxLength(20);

        entity.Property(e => e.Reason)
            .HasMaxLength(500);

        entity.Property(e => e.CreatedAt)
            .HasColumnType("timestamp with time zone");

        // One entry of each kind per order: replays and duplicate events no-op.
        entity.HasIndex(e => new { e.OrderId, e.Type })
            .IsUnique()
            .HasFilter("\"OrderId\" IS NOT NULL");

        // Ledger for one customer, newest first.
        entity.HasIndex(e => new { e.CustomerId, e.CreatedAt });

        entity.HasOne(e => e.Customer)
            .WithMany()
            .HasForeignKey(e => e.CustomerId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
