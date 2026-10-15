using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using Banking.Infrastructure.Auth;
using Banking.IntegrationTests.Support;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Banking.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class JwtAuthenticationTests(BankingApiFactory factory)
{
    [Fact]
    public async Task should_reject_missing_access_token()
    {
        await AssertUnauthorizedAsync();
    }

    [Fact]
    public async Task should_reject_invalid_signature()
    {
        var token = CreateToken(signingKey: RandomNumberGenerator.GetBytes(32));

        await AssertUnauthorizedAsync(token);
    }

    [Fact]
    public async Task should_reject_expired_token()
    {
        // Well outside the configured one-minute clock skew; no waiting is needed.
        var token = CreateToken(expires: DateTime.UtcNow.AddMinutes(-10));

        await AssertUnauthorizedAsync(token);
    }

    [Fact]
    public async Task should_reject_incorrect_issuer()
    {
        var token = CreateToken(issuer: "untrusted-issuer");

        await AssertUnauthorizedAsync(token);
    }

    [Fact]
    public async Task should_reject_incorrect_audience()
    {
        var token = CreateToken(audience: "untrusted-audience");

        await AssertUnauthorizedAsync(token);
    }

    private string CreateToken(
        byte[]? signingKey = null,
        DateTime? expires = null,
        string? issuer = null,
        string? audience = null)
    {
        var options = factory.Services.GetRequiredService<IOptions<JwtOptions>>().Value;
        var token = new JwtSecurityToken(
            issuer: issuer ?? options.Issuer,
            audience: audience ?? options.Audience,
            claims:
            [
                new Claim(JwtRegisteredClaimNames.Sub, Guid.NewGuid().ToString()),
                new Claim("role", "Customer")
            ],
            expires: expires ?? DateTime.UtcNow.AddMinutes(15),
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(signingKey ?? options.GetSigningKeyBytes()),
                SecurityAlgorithms.HmacSha256));

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private async Task AssertUnauthorizedAsync(string? token = null)
    {
        using var httpClient = factory.CreateClient();
        using var request = BankingApiClient.CreateRequest(HttpMethod.Get, "/api/v1/accounts", token);
        using var response = await httpClient.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        response.Headers.WwwAuthenticate.Should().Contain(header => header.Scheme == "Bearer");
    }
}
