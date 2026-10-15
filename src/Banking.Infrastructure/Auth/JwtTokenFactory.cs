using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.IdentityModel.Tokens;

namespace Banking.Infrastructure.Auth;

internal static class JwtTokenFactory
{
    public static string Create(
        UserRecord user,
        JwtOptions options,
        DateTimeOffset expiresOn,
        bool isDemo = false)
    {
        var claims = new List<Claim>
        {
            new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new Claim(JwtRegisteredClaimNames.Email, user.Email),
            new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
            new Claim("role", user.Role)
        };

        if (isDemo)
        {
            claims.Add(new Claim("demo_session", user.Id.ToString()));
        }

        var signingKey = new SymmetricSecurityKey(options.GetSigningKeyBytes());
        var credentials = new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256);

        var token = new JwtSecurityToken(
            issuer: options.Issuer,
            audience: options.Audience,
            claims: claims,
            expires: expiresOn.UtcDateTime,
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}

