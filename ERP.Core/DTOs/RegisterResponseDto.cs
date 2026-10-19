namespace ERP.Core.DTOs;

/// <summary>
/// Result of self-registration (Stage 18.5). Deliberately contains no token:
/// the account is pending administrator approval and cannot sign in yet.
/// </summary>
public class RegisterResponseDto
{
    public string Username { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
}
