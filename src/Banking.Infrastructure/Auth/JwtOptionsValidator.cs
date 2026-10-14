using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Banking.Infrastructure.Auth;

public sealed class JwtOptionsValidator(IHostEnvironment environment) : IValidateOptions<JwtOptions>
{
    public ValidateOptionsResult Validate(string? name, JwtOptions options)
    {
        var failures = new List<string>();
        if (string.IsNullOrWhiteSpace(options.Issuer))
        {
            failures.Add("Jwt:Issuer is required.");
        }

        if (string.IsNullOrWhiteSpace(options.Audience))
        {
            failures.Add("Jwt:Audience is required.");
        }

        if (options.AccessTokenMinutes <= 0)
        {
            failures.Add("Jwt:AccessTokenMinutes must be positive.");
        }

        if (options.RefreshTokenDays <= 0)
        {
            failures.Add("Jwt:RefreshTokenDays must be positive.");
        }

        var key = options.GetSigningKeyBytes();
        var validKey = key.Length >= 32 && key.Distinct().Count() > 1;
        if (!environment.IsDevelopment())
        {
            try
            {
                Convert.FromBase64String(options.SigningKey);
            }
            catch (FormatException)
            {
                validKey = false;
            }

            var decoded = System.Text.Encoding.UTF8.GetString(key);
            if (decoded.Contains("development", StringComparison.OrdinalIgnoreCase)
                || decoded.Contains("change-before-production", StringComparison.OrdinalIgnoreCase))
            {
                validKey = false;
            }
        }

        if (!validKey)
        {
            failures.Add("Jwt:SigningKey must contain at least 32 random bytes encoded as base64 outside Development.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
