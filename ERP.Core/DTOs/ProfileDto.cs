using ERP.Core.Enums;

namespace ERP.Core.DTOs;

/// <summary>
/// Current user's profile (Stage 17.1). <see cref="Role"/> is serialized as the
/// numeric enum value, same convention as registration input.
/// </summary>
public class ProfileDto
{
    public string Email { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
    public string? FirstName { get; set; }
    public string? LastName { get; set; }
    public UserRole Role { get; set; }
    public DateTime CreatedAt { get; set; }
}
