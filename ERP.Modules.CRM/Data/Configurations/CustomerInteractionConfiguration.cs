using ERP.Modules.CRM.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ERP.Modules.CRM.Data.Configurations;

public class CustomerInteractionConfiguration : IEntityTypeConfiguration<CustomerInteraction>
{
    public void Configure(EntityTypeBuilder<CustomerInteraction> entity)
    {
        entity.Property(e => e.Type)
            .HasConversion<string>()
            .HasMaxLength(20);

        entity.Property(e => e.Subject)
            .IsRequired()
            .HasMaxLength(200);

        entity.Property(e => e.Notes)
            .HasMaxLength(2000);

        entity.Property(e => e.OccurredAt)
            .HasColumnType("timestamp with time zone");

        entity.Property(e => e.CreatedBy)
            .IsRequired()
            .HasMaxLength(256);

        entity.Property(e => e.CreatedAt)
            .HasColumnType("timestamp with time zone");

        // Timeline for one customer, newest first.
        entity.HasIndex(e => new { e.CustomerId, e.OccurredAt });

        entity.HasOne(e => e.Customer)
            .WithMany(e => e.Interactions)
            .HasForeignKey(e => e.CustomerId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
