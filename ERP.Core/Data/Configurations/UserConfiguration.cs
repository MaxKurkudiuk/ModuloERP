using ERP.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ERP.Core.Data.Configurations;

public class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> entity)
    {
        entity.Property(e => e.Username)
            .HasMaxLength(100);

        entity.Property(e => e.FirstName)
            .HasMaxLength(100);

        entity.Property(e => e.LastName)
            .HasMaxLength(100);

        entity.Property(e => e.Email)
            .HasMaxLength(254);

        entity.HasIndex(e => e.Email)
            .IsUnique();

        entity.Property(e => e.PasswordHash)
            .HasMaxLength(256);

        entity.Property(e => e.Role)
            .HasConversion<string>()
            .HasMaxLength(32);

        entity.Property(e => e.Status)
            .HasConversion<string>()
            .HasMaxLength(32);
    }
}
