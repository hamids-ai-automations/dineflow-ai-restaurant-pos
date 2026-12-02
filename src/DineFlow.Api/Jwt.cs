using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using DineFlow.Application.Services;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace DineFlow.Api;

/// <summary>Token signing settings. The key is never stored in a committed file.</summary>
public sealed class JwtOptions
{
    public const string Issuer = "DineFlow";
    public const string Audience = "DineFlow.Clients";

    public JwtOptions(string? key, int lifetimeMinutes = 480)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
            Console.WriteLine("[DineFlow] No JWT key configured; using an ephemeral key. " +
                              "Set DINEFLOW_JWT_KEY or Jwt:Key so tokens survive a restart.");
        }
        else if (Encoding.UTF8.GetByteCount(key!) < 32)
        {
            // HMAC-SHA256 needs a 256-bit key; stretch short secrets instead of failing at signing time.
            key = Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(key!)));
        }

        Key = key!;
        LifetimeMinutes = lifetimeMinutes <= 0 ? 480 : lifetimeMinutes;
    }

    public string Key { get; }
    public int LifetimeMinutes { get; }
}

public sealed record IssuedToken(string Token, DateTime ExpiresUtc);

public static class JwtTokens
{
    public static IssuedToken Create(AuthenticatedUser user, JwtOptions options)
    {
        var expires = DateTime.UtcNow.AddMinutes(options.LifetimeMinutes);

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.EmployeeId.ToString()),
            new(ClaimTypes.Name, user.FullName),
            new(ClaimTypes.Role, user.Role),
            new("branch", user.BranchId.ToString())
        };

        claims.AddRange(user.Permissions
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => new Claim("perm", p)));

        var descriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            Issuer = JwtOptions.Issuer,
            Audience = JwtOptions.Audience,
            Expires = expires,
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(options.Key)),
                SecurityAlgorithms.HmacSha256)
        };

        return new IssuedToken(new JsonWebTokenHandler().CreateToken(descriptor), expires);
    }
}
