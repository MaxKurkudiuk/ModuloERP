using ERP.Modules.Delivery.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ERP.Modules.Delivery.Data.Configurations;

public class DeliveryProviderConfiguration : IEntityTypeConfiguration<DeliveryProvider>
{
    public void Configure(EntityTypeBuilder<DeliveryProvider> entity)
    {
        entity.Property(e => e.Code)
            .HasConversion<string>()
            .HasMaxLength(32);

        entity.Property(e => e.Name)
            .IsRequired()
            .HasMaxLength(200);

        entity.Property(e => e.ApiUrl)
            .IsRequired()
            .HasMaxLength(300);

        entity.Property(e => e.ApiKey)
            .HasMaxLength(200);

        entity.Property(e => e.CreatedAt)
            .HasColumnType("timestamp with time zone");

        entity.Property(e => e.UpdatedAt)
            .HasColumnType("timestamp with time zone");

        // One registry row per carrier: the code picks the API client, so a
        // duplicate would make shipments ambiguous.
        entity.HasIndex(e => e.Code)
            .IsUnique();
    }
}
