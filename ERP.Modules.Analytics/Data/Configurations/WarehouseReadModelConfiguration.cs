using ERP.Modules.Analytics.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ERP.Modules.Analytics.Data.Configurations;

public class WarehouseReadModelConfiguration : IEntityTypeConfiguration<WarehouseReadModel>
{
    public void Configure(EntityTypeBuilder<WarehouseReadModel> entity)
    {
        entity.ToTable("WarehouseReadModels");
        entity.HasKey(e => e.WarehouseId);

        entity.Property(e => e.WarehouseId).ValueGeneratedNever();

        entity.Property(e => e.Name).IsRequired().HasMaxLength(200);
        entity.Property(e => e.Location).HasMaxLength(200);
        entity.Property(e => e.UpdatedAt).HasColumnType("timestamp with time zone");

        entity.HasIndex(e => e.Name);
    }
}
