using ERP.Modules.Purchasing.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ERP.Modules.Purchasing.Data.Configurations;

public class SupplierConfiguration : IEntityTypeConfiguration<Supplier>
{
    public void Configure(EntityTypeBuilder<Supplier> entity)
    {
        entity.Property(e => e.Code)
            .IsRequired()
            .HasMaxLength(32);

        entity.Property(e => e.Name)
            .IsRequired()
            .HasMaxLength(200);

        entity.Property(e => e.CreatedAt)
            .HasColumnType("timestamp with time zone");

        entity.Property(e => e.UpdatedAt)
            .HasColumnType("timestamp with time zone");

        // Unique supplier code (case-insensitive lookup is an application concern).
        entity.HasIndex(e => e.Code)
            .IsUnique();

        // Listing/search filters.
        entity.HasIndex(e => e.Name);
        entity.HasIndex(e => e.IsActive);
    }
}
