using ERP.Core.Data;
using ERP.Core.DTOs;
using ERP.Core.Entities;
using ERP.Core.Enums;
using ERP.Core.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ERP.API.Controllers;

[ApiController]
[Route("api/v1/[controller]")]
public class AuthController(CoreDbContext db, IJwtTokenService tokens) : ControllerBase
{
    private readonly CoreDbContext _db = db;
    private readonly IJwtTokenService _tokens = tokens;

    [HttpPost("register")]
    public async Task<ActionResult<RegisterResponseDto>> Register(RegisterRequestDto request)
    {
        var email = request.Email.Trim().ToLowerInvariant();

        if (await _db.Users.AnyAsync(u => u.Email == email))
        {
            return Conflict("Email is already registered.");
        }

        var firstName = request.FirstName.Trim();
        var lastName = request.LastName.Trim();

        var user = new User
        {
            FirstName = firstName,
            LastName = lastName,
            Email = email,
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.Password),
            Role = request.Role,
            Status = UserStatus.PendingApproval
        };

        _db.Users.Add(user);
        await _db.SaveChangesAsync();

        // No token: self-registered accounts stay locked until an administrator
        // activates them (Stage 18.5).
        return Accepted(new RegisterResponseDto
        {
            FirstName = firstName,
            LastName = lastName,
            Email = user.Email,
            Role = user.Role.ToString(),
            Status = user.Status.ToString()
        });
    }

    [HttpPost("login")]
    public async Task<ActionResult<AuthResponseDto>> Login(LoginRequestDto request)
    {
        var email = request.Email.Trim().ToLowerInvariant();
        var user = await _db.Users.SingleOrDefaultAsync(u => u.Email == email);

        if (user is null || !BCrypt.Net.BCrypt.Verify(request.Password, user.PasswordHash))
        {
            return Unauthorized("Invalid email or password.");
        }

        if (user.Status == UserStatus.Blocked)
        {
            return StatusCode(
                StatusCodes.Status403Forbidden,
                "Акаунт заблокований адміністратором.");
        }

        if (user.Status != UserStatus.Active)
        {
            return StatusCode(
                StatusCodes.Status403Forbidden,
                "Акаунт очікує підтвердження адміністратора.");
        }

        return Ok(ToResponse(user));
    }

    private AuthResponseDto ToResponse(User user) => new()
    {
        Token = _tokens.GenerateToken(user),
        FirstName = user.FirstName,
        LastName = user.LastName,
        Email = user.Email,
        Role = user.Role.ToString()
    };
}
