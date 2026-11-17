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

        entity.Property(e => e.ContactPerson)
            .HasMaxLength(200);

        entity.Property(e => e.Email)
            .HasMaxLength(200);

        entity.Property(e => e.Phone)
            .HasMaxLength(50);

        entity.Property(e => e.Address)
            .HasMaxLength(300);

        entity.Property(e => e.DeliveryTerms)
            .HasMaxLength(200);

        entity.Property(e => e.MinOrderAmount)
            .HasPrecision(14, 2);

        entity.Property(e => e.Currency)
            .IsRequired()
            .HasMaxLength(10)
            .HasDefaultValue("UAH");

        entity.Property(e => e.Notes)
            .HasMaxLength(1000);

        entity.Property(e => e.CreatedAt)
            .HasColumnType("timestamp with time zone");

        entity.Property(e => e.UpdatedAt)
            .HasColumnType("timestamp with time zone");

        // Unique supplier code (stored upper-case, so the index is case-insensitive
        // for every code the service writes).
        entity.HasIndex(e => e.Code)
            .IsUnique();

        // Listing/search filters.
        entity.HasIndex(e => e.Name);
        entity.HasIndex(e => e.Email);
        entity.HasIndex(e => e.IsActive);
    }
}
