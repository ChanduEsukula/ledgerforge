using System.Text;

namespace Banking.Infrastructure.Auth;

public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    public string Issuer { get; set; } = string.Empty;

    public string Audience { get; set; } = string.Empty;

    public string SigningKey { get; set; } = string.Empty;

    public int AccessTokenMinutes { get; set; } = 15;

    public int RefreshTokenDays { get; set; } = 7;

    public byte[] GetSigningKeyBytes()
    {
        // Production keys are base64. Preserve explicitly Development-only legacy keys.
        try
        {
            return Convert.FromBase64String(SigningKey);
        }
        catch (FormatException)
        {
            return Encoding.UTF8.GetBytes(SigningKey);
        }
    }
}
