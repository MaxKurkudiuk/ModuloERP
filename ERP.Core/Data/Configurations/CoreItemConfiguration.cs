using ERP.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ERP.Core.Data.Configurations;

public class CoreItemConfiguration : IEntityTypeConfiguration<CoreItem>
{
    public void Configure(EntityTypeBuilder<CoreItem> entity)
    {
        entity.Property(e => e.Code)
            .HasMaxLength(64);

        entity.HasIndex(e => e.Code)
            .IsUnique();

        entity.Property(e => e.Name)
            .HasMaxLength(255);

        entity.Property(e => e.Type)
            .HasMaxLength(32);

        entity.Property(e => e.BasePrice)
            .HasPrecision(10, 2);
    }
}
