namespace ERP.Core.DTOs;

/// <summary>
/// Editable part of the profile (Stage 18.3). Names stay optional so accounts
/// created before Stage 17 can fill them in later; Email is the login identity.
/// </summary>
public class UpdateProfileDto
{
    public string Username { get; set; } = string.Empty;
    public string? FirstName { get; set; }
    public string? LastName { get; set; }
    public string Email { get; set; } = string.Empty;

    // Required only when Email actually changes (Stage 18.4): email is the
    // login identity, so the current password proves account ownership.
    public string? CurrentPassword { get; set; }
}
