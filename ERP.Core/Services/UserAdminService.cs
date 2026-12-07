using ERP.Core.Data;
using ERP.Core.DTOs;
using ERP.Core.Entities;
using ERP.Core.Enums;
using Microsoft.EntityFrameworkCore;

namespace ERP.Core.Services;

/// <summary>
/// Scoped <see cref="IUserAdminService"/> (Stage 25). Users stay in
/// <see cref="CoreDbContext"/>; the admin API is a thin HTTP layer on top.
/// <para>
/// Mutations throw <see cref="KeyNotFoundException"/> for an unknown id and
/// <see cref="InvalidOperationException"/> for a forbidden transition; the
/// shared exception middleware maps those to 404/400 with the Ukrainian message.
/// </para>
/// </summary>
public sealed class UserAdminService(CoreDbContext db) : IUserAdminService
{
    private const int DefaultPageSize = 25;
    private const int MaxPageSize = 100;

    private readonly CoreDbContext _db = db;

    public async Task<PagedResult<UserListDto>> GetUsersAsync(
        UserQuery query, CancellationToken cancellationToken = default)
    {
        var page = query.Page < 1 ? 1 : query.Page;
        var pageSize = query.PageSize <= 0
            ? DefaultPageSize
            : Math.Min(query.PageSize, MaxPageSize);

        var users = _db.Users.AsNoTracking();

        if (query.Status is UserStatus status)
        {
            users = users.Where(u => u.Status == status);
        }

        if (query.Role is UserRole role)
        {
            users = users.Where(u => u.Role == role);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = $"%{query.Search.Trim()}%";
            users = users.Where(u =>
                EF.Functions.ILike(u.Email, pattern) ||
                (u.FirstName != null && EF.Functions.ILike(u.FirstName, pattern)) ||
                (u.LastName != null && EF.Functions.ILike(u.LastName, pattern)));
        }

        var totalCount = await users.CountAsync(cancellationToken);

        var rows = await users
            .OrderByDescending(u => u.CreatedAt)
            .ThenBy(u => u.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return new PagedResult<UserListDto>
        {
            Items = rows.Select(MapList).ToList(),
            TotalCount = totalCount,
            Page = page,
            PageSize = pageSize,
        };
    }

    public async Task<UserDetailsDto?> GetUserAsync(
        int id, CancellationToken cancellationToken = default)
    {
        var user = await _db.Users
            .AsNoTracking()
            .SingleOrDefaultAsync(u => u.Id == id, cancellationToken);

        return user is null ? null : MapDetails(user);
    }

    public async Task<UserDetailsDto> ActivateAsync(
        int id, CancellationToken cancellationToken = default)
    {
        var user = await FindAsync(id, cancellationToken);

        if (user.Status == UserStatus.Active)
        {
            throw new InvalidOperationException("Користувач вже активний.");
        }

        if (user.Status == UserStatus.Blocked)
        {
            throw new InvalidOperationException(
                "Користувач заблокований; спочатку розблокуйте його.");
        }

        user.Status = UserStatus.Active;
        await _db.SaveChangesAsync(cancellationToken);

        return MapDetails(user);
    }

    public async Task<UserDetailsDto> BlockAsync(
        int id, int currentUserId, CancellationToken cancellationToken = default)
    {
        if (id == currentUserId)
        {
            throw new InvalidOperationException("Не можна заблокувати власний акаунт.");
        }

        var user = await FindAsync(id, cancellationToken);

        if (user.Status == UserStatus.Blocked)
        {
            throw new InvalidOperationException("Користувач вже заблокований.");
        }

        user.Status = UserStatus.Blocked;
        await _db.SaveChangesAsync(cancellationToken);

        return MapDetails(user);
    }

    public async Task<UserDetailsDto> UnblockAsync(
        int id, CancellationToken cancellationToken = default)
    {
        var user = await FindAsync(id, cancellationToken);

        if (user.Status != UserStatus.Blocked)
        {
            throw new InvalidOperationException("Користувач не заблокований.");
        }

        user.Status = UserStatus.Active;
        await _db.SaveChangesAsync(cancellationToken);

        return MapDetails(user);
    }

    public async Task<UserDetailsDto> UpdateRoleAsync(
        int id, UserRole role, int currentUserId, CancellationToken cancellationToken = default)
    {
        if (id == currentUserId)
        {
            throw new InvalidOperationException("Не можна змінити власну роль.");
        }

        var user = await FindAsync(id, cancellationToken);
        user.Role = role;
        await _db.SaveChangesAsync(cancellationToken);

        return MapDetails(user);
    }

    private async Task<User> FindAsync(int id, CancellationToken cancellationToken)
        => await _db.Users.SingleOrDefaultAsync(u => u.Id == id, cancellationToken)
           ?? throw new KeyNotFoundException("Користувача не знайдено.");

    private static UserListDto MapList(User user) => new()
    {
        Id = user.Id,
        Email = user.Email,
        DisplayName = user.DisplayName,
        Role = user.Role,
        Status = user.Status,
        CreatedAt = user.CreatedAt,
    };

    private static UserDetailsDto MapDetails(User user) => new()
    {
        Id = user.Id,
        FirstName = user.FirstName,
        LastName = user.LastName,
        Email = user.Email,
        Role = user.Role,
        Status = user.Status,
        CreatedAt = user.CreatedAt,
    };
}
