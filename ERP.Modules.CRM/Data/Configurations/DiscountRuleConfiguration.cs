using ERP.Modules.CRM.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ERP.Modules.CRM.Data.Configurations;

public class DiscountRuleConfiguration : IEntityTypeConfiguration<DiscountRule>
{
    public void Configure(EntityTypeBuilder<DiscountRule> entity)
    {
        entity.Property(e => e.Name)
            .IsRequired()
            .HasMaxLength(200);

        entity.Property(e => e.Type)
            .HasConversion<string>()
            .HasMaxLength(20);

        entity.Property(e => e.Value)
            .HasPrecision(14, 2);

        entity.Property(e => e.AppliesToTier)
            .HasConversion<string>()
            .HasMaxLength(20);

        entity.Property(e => e.AppliesToSegment)
            .HasConversion<string>()
            .HasMaxLength(20);

        entity.Property(e => e.MinOrderAmount)
            .HasPrecision(14, 2);

        entity.Property(e => e.ValidFrom)
            .HasColumnType("timestamp with time zone");

        entity.Property(e => e.ValidTo)
            .HasColumnType("timestamp with time zone");

        entity.Property(e => e.CreatedAt)
            .HasColumnType("timestamp with time zone");

        entity.Property(e => e.UpdatedAt)
            .HasColumnType("timestamp with time zone");

        // Rule resolution scans active rules ordered by priority.
        entity.HasIndex(e => new { e.IsActive, e.Priority });
    }
}
