using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace ERP.Gateway.Tests;

internal static class TestTokens
{
    public const string Secret = "gateway_test_secret_0123456789abcdefghijklmnopqrstuvwxyz";
    public const string Issuer = "ModuloERP.API";
    public const string Audience = "ModuloERP.Angular";

    public static string Create(
        string role,
        string secret = Secret,
        string issuer = Issuer,
        string audience = Audience,
        DateTime? expires = null,
        string subject = "42")
    {
        var claims = new[]
        {
            new Claim(JwtRegisteredClaimNames.Sub, subject),
            new Claim(JwtRegisteredClaimNames.Email, "gateway-test@example.com"),
            // ERP.API issues standard claim types; the gateway keeps the
            // default inbound claim mapping, so role checks must use them too.
            new Claim(System.Security.Claims.ClaimTypes.Name, "Gateway Test User"),
            new Claim(System.Security.Claims.ClaimTypes.Role, role),
        };

        var credentials = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret)),
            SecurityAlgorithms.HmacSha256);

        var token = new JwtSecurityToken(
            issuer: issuer,
            audience: audience,
            claims: claims,
            notBefore: DateTime.UtcNow.AddHours(-2),
            expires: expires ?? DateTime.UtcNow.AddHours(1),
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    public static string CreateAlgNone(string role = "Admin")
    {
        static string Base64Url(string value) =>
            Convert.ToBase64String(Encoding.UTF8.GetBytes(value))
                .TrimEnd('=')
                .Replace('+', '-')
                .Replace('/', '_');

        var header = Base64Url("{\"alg\":\"none\",\"typ\":\"JWT\"}");
        var expires = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds();
        var payload = Base64Url(
            $"{{\"sub\":\"42\",\"{System.Security.Claims.ClaimTypes.Role}\":\"{role}\",\"iss\":\"{Issuer}\",\"aud\":\"{Audience}\",\"exp\":{expires}}}");
        return $"{header}.{payload}.";
    }
}
