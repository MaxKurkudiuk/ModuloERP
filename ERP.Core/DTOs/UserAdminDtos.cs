using ERP.Core.Enums;

namespace ERP.Core.DTOs;

/// <summary>
/// Admin list row (Stage 25). <see cref="DisplayName"/> falls back to the email
/// for legacy accounts that never stored a name.
/// </summary>
public class UserListDto
{
    public int Id { get; set; }
    public string Email { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public UserRole Role { get; set; }
    public UserStatus Status { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>Admin details of one account (Stage 25).</summary>
public class UserDetailsDto
{
    public int Id { get; set; }
    public string? FirstName { get; set; }
    public string? LastName { get; set; }
    public string Email { get; set; } = string.Empty;
    public UserRole Role { get; set; }
    public UserStatus Status { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>
/// Body of <c>PATCH /api/users/{id}/status</c>. Nullable so a missing property
/// is a validation error instead of silently defaulting to <see cref="UserStatus.Active"/>.
/// </summary>
public class UpdateUserStatusDto
{
    public UserStatus? Status { get; set; }
}

/// <summary>
/// Body of <c>PATCH /api/users/{id}/role</c>. Nullable for the same reason as
/// <see cref="UpdateUserStatusDto"/> (missing value would default to Admin).
/// </summary>
public class UpdateUserRoleDto
{
    public UserRole? Role { get; set; }
}

/// <summary>
/// Query string of <c>GET /api/users</c>. Null filters mean "no filter";
/// paging is clamped in the service.
/// </summary>
public class UserQuery
{
    public string? Search { get; set; }
    public UserStatus? Status { get; set; }
    public UserRole? Role { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 25;
}
