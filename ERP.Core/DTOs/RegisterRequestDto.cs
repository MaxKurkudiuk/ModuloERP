using System.ComponentModel.DataAnnotations;
using ERP.Core.Enums;

namespace ERP.Core.DTOs;

public class RegisterRequestDto
{
    [Required]
    [MaxLength(100)]
    public string Username { get; set; } = string.Empty;

    // Required since Stage 18.5; older accounts may still have no names.
    [Required(ErrorMessage = "Введіть ім'я.")]
    [MaxLength(100, ErrorMessage = "Ім'я не може перевищувати 100 символів.")]
    public string FirstName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Введіть прізвище.")]
    [MaxLength(100, ErrorMessage = "Прізвище не може перевищувати 100 символів.")]
    public string LastName { get; set; } = string.Empty;

    [Required]
    [EmailAddress]
    [MaxLength(254)]
    public string Email { get; set; } = string.Empty;

    [Required]
    [MinLength(8)]
    public string Password { get; set; } = string.Empty;

    public UserRole Role { get; set; } = UserRole.WarehouseWorker;
}
