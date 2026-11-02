using ERP.Modules.Finance.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ERP.Modules.Finance.Data.Configurations;

public class InvoiceItemConfiguration : IEntityTypeConfiguration<InvoiceItem>
{
    public void Configure(EntityTypeBuilder<InvoiceItem> entity)
    {
        entity.Property(e => e.ItemCode)
            .IsRequired()
            .HasMaxLength(64);

        entity.Property(e => e.ItemName)
            .IsRequired()
            .HasMaxLength(200);

        entity.Property(e => e.UnitPrice)
            .HasPrecision(14, 2);

        entity.Property(e => e.LineTotal)
            .HasPrecision(14, 2);

        // Cascade from invoice; historical snapshot of names/prices.
        entity.HasOne(e => e.Invoice)
            .WithMany()
            .HasForeignKey(e => e.InvoiceId)
            .OnDelete(DeleteBehavior.Cascade);

        entity.HasIndex(e => e.InvoiceId);
        entity.HasIndex(e => e.ItemId);
    }
}
