using ERP.Modules.CRM.Entities;
using ERP.Modules.CRM.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ERP.Modules.CRM.Data.Configurations;

public class CustomerConfiguration : IEntityTypeConfiguration<Customer>
{
    public void Configure(EntityTypeBuilder<Customer> entity)
    {
        entity.Property(e => e.Code)
            .IsRequired()
            .HasMaxLength(20)
            // Stable CUS-000001 numbering shared by new customers and legacy
            // backfill. The sequence is created by CrmDbContext.OnModelCreating.
            .HasDefaultValueSql("'CUS-' || lpad(nextval('crm.\"CustomerCodeSeq\"')::text, 6, '0')");

        entity.Property(e => e.Name)
            .IsRequired()
            .HasMaxLength(200);

        entity.Property(e => e.Phone)
            .HasMaxLength(32);

        entity.Property(e => e.Email)
            .HasMaxLength(200);

        entity.Property(e => e.Address)
            .HasMaxLength(500);

        entity.Property(e => e.Notes)
            .HasMaxLength(1000);

        entity.Property(e => e.Status)
            .HasConversion<string>()
            .HasMaxLength(20);

        entity.Property(e => e.TotalSpent)
            .HasPrecision(14, 2);

        entity.Property(e => e.PipelineAmount)
            .HasPrecision(14, 2);

        entity.Property(e => e.FirstOrderAt)
            .HasColumnType("timestamp with time zone");

        entity.Property(e => e.LastOrderAt)
            .HasColumnType("timestamp with time zone");

        entity.Property(e => e.RfmScore)
            .IsRequired()
            .HasMaxLength(3);

        entity.Property(e => e.RfmSegment)
            .HasConversion<string>()
            .HasMaxLength(20);

        entity.Property(e => e.CreatedAt)
            .HasColumnType("timestamp with time zone");

        entity.Property(e => e.UpdatedAt)
            .HasColumnType("timestamp with time zone");

        // Unique customer code.
        entity.HasIndex(e => e.Code)
            .IsUnique();

        // Phone/email are optional (legacy rows may lack them) but must be
        // unique when present.
        entity.HasIndex(e => e.Phone)
            .IsUnique()
            .HasFilter("\"Phone\" IS NOT NULL");

        entity.HasIndex(e => e.Email)
            .IsUnique()
            .HasFilter("\"Email\" IS NOT NULL");

        // Listing/search filters and sorting.
        entity.HasIndex(e => e.Name);
        entity.HasIndex(e => e.Status);
        entity.HasIndex(e => e.RfmSegment);
        entity.HasIndex(e => e.TotalSpent);

        // 1:1 loyalty account (unique FK lives in LoyaltyAccountConfiguration).
        entity.HasOne(e => e.LoyaltyAccount)
            .WithOne(e => e.Customer)
            .HasForeignKey<LoyaltyAccount>(e => e.CustomerId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
