using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using ERP.Core.DTOs;
using ERP.Core.Enums;
using ERP.Core.Services;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ERP.API.Controllers;

/// <summary>
/// Administrator user management (Stage 25): paged list with filters, details,
/// activation of pending accounts, blocking/unblocking and role changes. Every
/// endpoint is Admin-only; an administrator cannot block themselves or change
/// their own role (400). Users are never deleted — blocking is the soft
/// alternative. Business rules live in <see cref="IUserAdminService"/>.
/// </summary>
[ApiController]
[Route("api/v1/users")]
[Authorize(Roles = "Admin")]
public class UsersController(
    IUserAdminService users,
    IValidator<UpdateUserStatusDto> statusValidator,
    IValidator<UpdateUserRoleDto> roleValidator) : ControllerBase
{
    private readonly IUserAdminService _users = users;
    private readonly IValidator<UpdateUserStatusDto> _statusValidator = statusValidator;
    private readonly IValidator<UpdateUserRoleDto> _roleValidator = roleValidator;

    /// <summary>
    /// Paged accounts, newest first. <c>search</c> matches email, first or last
    /// name case-insensitively; <c>status</c>/<c>role</c> are optional filters.
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<PagedResult<UserListDto>>> GetUsers(
        [FromQuery] UserQuery query, CancellationToken cancellationToken)
        => Ok(await _users.GetUsersAsync(query, cancellationToken));

    /// <summary>Details of one account; 404 when the id does not exist.</summary>
    [HttpGet("{id:int}")]
    public async Task<ActionResult<UserDetailsDto>> GetUser(
        int id, CancellationToken cancellationToken)
    {
        var user = await _users.GetUserAsync(id, cancellationToken);
        return user is null ? NotFoundUser() : Ok(user);
    }

    /// <summary>Approves a pending account (<c>PendingApproval → Active</c>).</summary>
    [HttpPatch("{id:int}/activate")]
    public async Task<ActionResult<UserDetailsDto>> Activate(
        int id, CancellationToken cancellationToken)
        => Ok(await _users.ActivateAsync(id, cancellationToken));

    /// <summary>Blocks an active or pending account; blocking yourself is rejected.</summary>
    [HttpPatch("{id:int}/block")]
    public async Task<ActionResult<UserDetailsDto>> Block(
        int id, CancellationToken cancellationToken)
    {
        var currentUserId = CurrentUserId();
        if (currentUserId is null)
        {
            return Unauthorized("JWT token does not contain a valid user id.");
        }

        return Ok(await _users.BlockAsync(id, currentUserId.Value, cancellationToken));
    }

    /// <summary>Restores a blocked account (<c>Blocked → Active</c>).</summary>
    [HttpPatch("{id:int}/unblock")]
    public async Task<ActionResult<UserDetailsDto>> Unblock(
        int id, CancellationToken cancellationToken)
        => Ok(await _users.UnblockAsync(id, cancellationToken));

    /// <summary>
    /// Single status setter used by the admin table: <c>Active</c> activates a
    /// pending account or unblocks a blocked one, <c>Blocked</c> blocks it.
    /// </summary>
    [HttpPatch("{id:int}/status")]
    public async Task<ActionResult<UserDetailsDto>> UpdateStatus(
        int id, [FromBody] UpdateUserStatusDto request, CancellationToken cancellationToken)
    {
        if (!await ValidateAsync(_statusValidator, request, cancellationToken))
        {
            return ValidationProblem(ModelState);
        }

        if (request.Status == UserStatus.Blocked)
        {
            var currentUserId = CurrentUserId();
            if (currentUserId is null)
            {
                return Unauthorized("JWT token does not contain a valid user id.");
            }

            return Ok(await _users.BlockAsync(id, currentUserId.Value, cancellationToken));
        }

        var user = await _users.GetUserAsync(id, cancellationToken);
        if (user is null)
        {
            return NotFoundUser();
        }

        return Ok(user.Status == UserStatus.Blocked
            ? await _users.UnblockAsync(id, cancellationToken)
            : await _users.ActivateAsync(id, cancellationToken));
    }

    /// <summary>Changes the role; changing your own role is rejected.</summary>
    [HttpPatch("{id:int}/role")]
    public async Task<ActionResult<UserDetailsDto>> UpdateRole(
        int id, [FromBody] UpdateUserRoleDto request, CancellationToken cancellationToken)
    {
        if (!await ValidateAsync(_roleValidator, request, cancellationToken))
        {
            return ValidationProblem(ModelState);
        }

        var currentUserId = CurrentUserId();
        if (currentUserId is null)
        {
            return Unauthorized("JWT token does not contain a valid user id.");
        }

        return Ok(await _users.UpdateRoleAsync(
            id, request.Role!.Value, currentUserId.Value, cancellationToken));
    }

    private NotFoundObjectResult NotFoundUser()
        => NotFound(new { message = "Користувача не знайдено." });

    // FluentValidation results are copied into ModelState so every failure keeps
    // the standard ASP.NET problem-details shape.
    private async Task<bool> ValidateAsync<T>(
        IValidator<T> validator, T request, CancellationToken cancellationToken)
    {
        var validation = await validator.ValidateAsync(request, cancellationToken);
        if (validation.IsValid)
        {
            return true;
        }

        foreach (var failure in validation.Errors)
        {
            ModelState.AddModelError(failure.PropertyName, failure.ErrorMessage);
        }

        return false;
    }

    private int? CurrentUserId()
    {
        // JwtTokenService stores the id in the "sub" claim, which ASP.NET Core
        // maps to ClaimTypes.NameIdentifier by default; check both to be
        // version-proof (same helper as ProfileController).
        var raw = User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? User.FindFirstValue(JwtRegisteredClaimNames.Sub);
        return int.TryParse(raw, out var userId) ? userId : null;
    }
}
