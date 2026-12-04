using ERP.Modules.Analytics.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ERP.Modules.Analytics.Data.Configurations;

public class StockLevelReadModelConfiguration : IEntityTypeConfiguration<StockLevelReadModel>
{
    public void Configure(EntityTypeBuilder<StockLevelReadModel> entity)
    {
        entity.ToTable("StockLevelReadModels");
        entity.HasKey(e => e.Id);

        entity.Property(e => e.WarehouseName).IsRequired().HasMaxLength(200);
        entity.Property(e => e.ItemCode).IsRequired().HasMaxLength(64);
        entity.Property(e => e.ItemName).IsRequired().HasMaxLength(200);
        entity.Property(e => e.UpdatedAt).HasColumnType("timestamp with time zone");

        // One row per warehouse+item; upserts target this key, so a replayed
        // event can never duplicate a stock line.
        entity.HasIndex(e => new { e.WarehouseId, e.ItemId }).IsUnique();

        entity.HasIndex(e => e.Quantity);
        entity.HasIndex(e => e.WarehouseId);
        entity.HasIndex(e => e.ItemName);
    }
}
