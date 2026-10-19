namespace ERP.Core.DTOs;

/// <summary>
/// Self-service password change (Stage 17.2). The current password is verified
/// against the stored BCrypt hash before the new one is hashed and saved.
/// </summary>
public class ChangePasswordDto
{
    public string CurrentPassword { get; set; } = string.Empty;
    public string NewPassword { get; set; } = string.Empty;
    public string ConfirmNewPassword { get; set; } = string.Empty;
}
