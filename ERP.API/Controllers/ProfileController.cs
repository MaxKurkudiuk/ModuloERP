using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using ERP.Core.Data;
using ERP.Core.DTOs;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ERP.API.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class ProfileController(
    CoreDbContext db,
    IValidator<ChangePasswordDto> passwordValidator,
    IValidator<UpdateProfileDto> profileValidator)
    : ControllerBase
{
    private readonly CoreDbContext _db = db;
    private readonly IValidator<ChangePasswordDto> _passwordValidator = passwordValidator;
    private readonly IValidator<UpdateProfileDto> _profileValidator = profileValidator;

    [HttpGet("me")]
    public async Task<ActionResult<ProfileDto>> GetMe()
    {
        var userId = CurrentUserId();
        if (userId is null)
        {
            return Unauthorized("JWT token does not contain a valid user id.");
        }

        var user = await _db.Users
            .AsNoTracking()
            .SingleOrDefaultAsync(u => u.Id == userId.Value);

        if (user is null)
        {
            return NotFound();
        }

        return Ok(new ProfileDto
        {
            Email = user.Email,
            Username = user.Username,
            FirstName = user.FirstName,
            LastName = user.LastName,
            Role = user.Role,
            CreatedAt = user.CreatedAt
        });
    }

    [HttpPut("update-info")]
    public async Task<ActionResult<ProfileDto>> UpdateInfo(UpdateProfileDto request)
    {
        var userId = CurrentUserId();
        if (userId is null)
        {
            return Unauthorized("JWT token does not contain a valid user id.");
        }

        var validation = await _profileValidator.ValidateAsync(request);
        if (!validation.IsValid)
        {
            foreach (var failure in validation.Errors)
            {
                ModelState.AddModelError(failure.PropertyName, failure.ErrorMessage);
            }
            return ValidationProblem(ModelState);
        }

        var user = await _db.Users.SingleOrDefaultAsync(u => u.Id == userId.Value);
        if (user is null)
        {
            return NotFound();
        }

        var email = request.Email.Trim().ToLowerInvariant();
        if (!string.Equals(user.Email, email, StringComparison.Ordinal))
        {
            // Verify ownership before the uniqueness check, so an attacker
            // cannot probe which emails are registered.
            if (string.IsNullOrWhiteSpace(request.CurrentPassword))
            {
                ModelState.AddModelError(
                    nameof(UpdateProfileDto.CurrentPassword), "Введіть поточний пароль.");
                return ValidationProblem(ModelState);
            }

            if (!BCrypt.Net.BCrypt.Verify(request.CurrentPassword, user.PasswordHash))
            {
                ModelState.AddModelError(
                    nameof(UpdateProfileDto.CurrentPassword), "Поточний пароль неправильний.");
                return ValidationProblem(ModelState);
            }

            var taken = await _db.Users.AnyAsync(u => u.Id != user.Id && u.Email == email);
            if (taken)
            {
                ModelState.AddModelError(
                    nameof(UpdateProfileDto.Email), "Цей email вже використовується.");
                return ValidationProblem(ModelState);
            }
        }

        user.Username = request.Username.Trim();
        user.FirstName = NormalizeName(request.FirstName);
        user.LastName = NormalizeName(request.LastName);
        user.Email = email;
        await _db.SaveChangesAsync();

        return Ok(new ProfileDto
        {
            Email = user.Email,
            Username = user.Username,
            FirstName = user.FirstName,
            LastName = user.LastName,
            Role = user.Role,
            CreatedAt = user.CreatedAt
        });
    }

    [HttpPost("change-password")]
    public async Task<IActionResult> ChangePassword(ChangePasswordDto request)
    {
        var userId = CurrentUserId();
        if (userId is null)
        {
            return Unauthorized("JWT token does not contain a valid user id.");
        }

        var validation = await _passwordValidator.ValidateAsync(request);
        if (!validation.IsValid)
        {
            foreach (var failure in validation.Errors)
            {
                ModelState.AddModelError(failure.PropertyName, failure.ErrorMessage);
            }
            return ValidationProblem(ModelState);
        }

        var user = await _db.Users.SingleOrDefaultAsync(u => u.Id == userId.Value);
        if (user is null)
        {
            return NotFound();
        }

        // Re-check the old password only after shape validation, so a weak new
        // password is reported without leaking whether the old one was correct.
        if (!BCrypt.Net.BCrypt.Verify(request.CurrentPassword, user.PasswordHash))
        {
            ModelState.AddModelError(
                nameof(ChangePasswordDto.CurrentPassword), "Поточний пароль неправильний.");
            return ValidationProblem(ModelState);
        }

        user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.NewPassword);
        await _db.SaveChangesAsync();

        return Ok();
    }

    private static string? NormalizeName(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private int? CurrentUserId()
    {
        // JwtTokenService stores the id in the "sub" claim, which ASP.NET Core maps
        // to ClaimTypes.NameIdentifier by default; check both to be version-proof.
        var raw = User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? User.FindFirstValue(JwtRegisteredClaimNames.Sub);
        return int.TryParse(raw, out var userId) ? userId : null;
    }
}
