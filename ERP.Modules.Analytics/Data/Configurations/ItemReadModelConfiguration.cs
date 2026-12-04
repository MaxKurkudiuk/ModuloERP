using ERP.Modules.Analytics.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ERP.Modules.Analytics.Data.Configurations;

public class ItemReadModelConfiguration : IEntityTypeConfiguration<ItemReadModel>
{
    public void Configure(EntityTypeBuilder<ItemReadModel> entity)
    {
        entity.ToTable("ItemReadModels");
        entity.HasKey(e => e.ItemId);

        // Ids are copied from core."Items"; the read model never generates them.
        entity.Property(e => e.ItemId).ValueGeneratedNever();

        entity.Property(e => e.Code).IsRequired().HasMaxLength(64);
        entity.Property(e => e.Name).IsRequired().HasMaxLength(200);
        entity.Property(e => e.BasePrice).HasPrecision(14, 2);
        entity.Property(e => e.UpdatedAt).HasColumnType("timestamp with time zone");

        entity.HasIndex(e => e.Code);
        entity.HasIndex(e => e.Name);
    }
}
