using ERP.Core.DTOs;
using ERP.Core.Enums;

namespace ERP.Core.Services;

/// <summary>
/// Administrator operations over <c>core."Users"</c> (Stage 25): browse, inspect
/// and change account status or role. Deletion is intentionally absent — blocking
/// is the soft alternative. Self-protection (an admin cannot block themselves or
/// change their own role) lives here so the controller stays thin.
/// </summary>
public interface IUserAdminService
{
    Task<PagedResult<UserListDto>> GetUsersAsync(
        UserQuery query, CancellationToken cancellationToken = default);

    /// <summary>Returns <c>null</c> when the id does not exist.</summary>
    Task<UserDetailsDto?> GetUserAsync(int id, CancellationToken cancellationToken = default);

    /// <summary>
    /// <c>PendingApproval → Active</c>. Throws <see cref="InvalidOperationException"/>
    /// when the account is already active or blocked.
    /// </summary>
    Task<UserDetailsDto> ActivateAsync(int id, CancellationToken cancellationToken = default);

    /// <summary>
    /// <c>Active/PendingApproval → Blocked</c>. Throws
    /// <see cref="InvalidOperationException"/> when blocking the caller themselves
    /// or when the account is already blocked.
    /// </summary>
    Task<UserDetailsDto> BlockAsync(
        int id, int currentUserId, CancellationToken cancellationToken = default);

    /// <summary>
    /// <c>Blocked → Active</c>. Throws <see cref="InvalidOperationException"/> when
    /// the account is not blocked.
    /// </summary>
    Task<UserDetailsDto> UnblockAsync(int id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Changes the role. Throws <see cref="InvalidOperationException"/> when the
    /// caller tries to change their own role.
    /// </summary>
    Task<UserDetailsDto> UpdateRoleAsync(
        int id, UserRole role, int currentUserId, CancellationToken cancellationToken = default);
}
