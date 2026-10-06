using System.ComponentModel.DataAnnotations;
using ERP.Core.Enums;

namespace ERP.Core.DTOs;

public class RegisterRequestDto
{
    [Required]
    [MaxLength(100)]
    public string Username { get; set; } = string.Empty;

    [Required]
    [EmailAddress]
    [MaxLength(254)]
    public string Email { get; set; } = string.Empty;

    [Required]
    [MinLength(8)]
    public string Password { get; set; } = string.Empty;

    public UserRole Role { get; set; } = UserRole.WarehouseWorker;
}
