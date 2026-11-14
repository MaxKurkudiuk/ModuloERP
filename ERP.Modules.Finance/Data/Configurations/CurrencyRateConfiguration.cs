using ERP.Modules.Finance.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ERP.Modules.Finance.Data.Configurations;

public class CurrencyRateConfiguration : IEntityTypeConfiguration<CurrencyRate>
{
    public void Configure(EntityTypeBuilder<CurrencyRate> entity)
    {
        entity.Property(e => e.CurrencyCode)
            .IsRequired()
            .HasMaxLength(10);

        entity.Property(e => e.Rate)
            .HasPrecision(18, 6);

        entity.Property(e => e.EffectiveDate)
            .HasColumnType("date");

        entity.Property(e => e.Source)
            .IsRequired()
            .HasMaxLength(50);

        entity.Property(e => e.FetchedAt)
            .HasColumnType("timestamp with time zone");

        // Uniqueness: one rate per currency per date.
        entity.HasIndex(e => new { e.CurrencyCode, e.EffectiveDate })
            .IsUnique();

        entity.HasIndex(e => e.EffectiveDate);
    }
}
