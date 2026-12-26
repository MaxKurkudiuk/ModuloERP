using ERP.Modules.Finance.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ERP.Modules.Finance.Data.Configurations;

public class CommittedOrderLineConfiguration : IEntityTypeConfiguration<CommittedOrderLine>
{
    public void Configure(EntityTypeBuilder<CommittedOrderLine> entity)
    {
        entity.Property(e => e.Code)
            .IsRequired()
            .HasMaxLength(64);

        entity.Property(e => e.Name)
            .IsRequired()
            .HasMaxLength(200);

        entity.Property(e => e.UnitPrice)
            .HasPrecision(14, 2);

        // The projection is always read by OrderId (header include or the
        // sync sweep); the FK index covers both.
        entity.HasIndex(e => e.OrderId);
    }
}