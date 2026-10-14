using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace Banking.IntegrationTests;

public sealed class JwtStartupTests
{
    public static IEnumerable<object[]> EncodedInvalidKeys =>
    [
        ["SigningKey", Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("local-development-signing-key-change-before-production-123456789"))],
        ["SigningKey", Convert.ToBase64String(RandomNumberGenerator.GetBytes(16))]
    ];

    [Theory]
    [MemberData(nameof(EncodedInvalidKeys))]
    [InlineData("SigningKey", null)]
    [InlineData("SigningKey", "")]
    [InlineData("SigningKey", "short")]
    [InlineData("SigningKey", "development-only-signing-key-change-before-production-123456789")]
    [InlineData("SigningKey", "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
    [InlineData("Issuer", "")]
    [InlineData("Audience", "")]
    [InlineData("AccessTokenMinutes", "0")]
    [InlineData("AccessTokenMinutes", "invalid")]
    [InlineData("RefreshTokenDays", "-1")]
    public void should_reject_invalid_production_configuration_before_database_access(string setting, string? value)
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Postgres"] = "Host=localhost;Port=1;Database=unused;Username=unused",
                    ["Jwt:Issuer"] = "startup-test",
                    ["Jwt:Audience"] = "startup-test",
                    ["Jwt:SigningKey"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
                    ["Jwt:AccessTokenMinutes"] = "15",
                    ["Jwt:RefreshTokenDays"] = "7",
                    [$"Jwt:{setting}"] = value
                }));
        });

        var exception = Assert.Throws<OptionsValidationException>(() => factory.CreateClient());

        Assert.Contains(exception.Failures, failure => failure.Contains(setting, StringComparison.Ordinal));
        if (!string.IsNullOrEmpty(value))
        {
            Assert.DoesNotContain(value, exception.Message);
        }
    }
}
