using ERP.Modules.CRM.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ERP.Modules.CRM.Data.Configurations;

public class LoyaltyAccountConfiguration : IEntityTypeConfiguration<LoyaltyAccount>
{
    public void Configure(EntityTypeBuilder<LoyaltyAccount> entity)
    {
        entity.Property(e => e.Tier)
            .HasConversion<string>()
            .HasMaxLength(20);

        entity.Property(e => e.UpdatedAt)
            .HasColumnType("timestamp with time zone");

        entity.HasIndex(e => e.CustomerId)
            .IsUnique();

        // PostgreSQL's xmin system column as an optimistic concurrency token:
        // a concurrent redemption on the same account fails instead of
        // silently overwriting the balance. Npgsql maps a uint row-version
        // shadow property to the existing xmin system column, so no real
        // column is created and the entity stays free of a CLR version field.
        entity.Property<uint>("xmin")
            .IsRowVersion();
    }
}
