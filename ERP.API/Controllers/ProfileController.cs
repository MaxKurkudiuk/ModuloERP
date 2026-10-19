using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using ERP.Core.Data;
using ERP.Core.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ERP.API.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class ProfileController(CoreDbContext db) : ControllerBase
{
    private readonly CoreDbContext _db = db;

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

    private int? CurrentUserId()
    {
        // JwtTokenService stores the id in the "sub" claim, which ASP.NET Core maps
        // to ClaimTypes.NameIdentifier by default; check both to be version-proof.
        var raw = User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? User.FindFirstValue(JwtRegisteredClaimNames.Sub);
        return int.TryParse(raw, out var userId) ? userId : null;
    }
}
