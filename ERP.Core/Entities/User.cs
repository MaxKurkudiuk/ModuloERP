using System.ComponentModel.DataAnnotations.Schema;
using ERP.Core.Enums;

namespace ERP.Core.Entities;

public class User
{
    public int Id { get; set; }
    public string? FirstName { get; set; }
    public string? LastName { get; set; }
    public string Email { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public UserRole Role { get; set; }

    // New accounts start pending (Stage 18.5); the migration keeps existing
    // accounts Active.
    public UserStatus Status { get; set; } = UserStatus.PendingApproval;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Human-readable identity (Stage 18.6): first + last name, falling back to
    /// the email for legacy accounts that never stored a name.
    /// </summary>
    [NotMapped]
    public string DisplayName
    {
        get
        {
            var fullName = $"{FirstName} {LastName}".Trim();
            return fullName.Length > 0 ? fullName : Email;
        }
    }
}
