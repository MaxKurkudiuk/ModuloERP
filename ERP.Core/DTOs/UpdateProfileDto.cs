namespace ERP.Core.DTOs;

/// <summary>
/// Editable part of the profile (Stage 18.3, updated in 18.6). Names are the
/// only human-readable identity now that Username is gone; Email is the login
/// identity.
/// </summary>
public class UpdateProfileDto
{
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;

    // Required only when Email actually changes (Stage 18.4): email is the
    // login identity, so the current password proves account ownership.
    public string? CurrentPassword { get; set; }
}
