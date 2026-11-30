using System.Data;
using Banking.Application.Abstractions.Clock;
using Banking.Application.Auth;
using Banking.Application.Exceptions;
using Banking.Infrastructure.Demo;
using Banking.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Banking.Infrastructure.Auth;

internal sealed class AuthService(
    BankingDbContext dbContext,
    IPasswordHasher passwordHasher,
    IRefreshTokenProtector refreshTokenProtector,
    IClock clock,
    IOptions<JwtOptions> jwtOptions,
    IOptions<DemoSessionOptions>? demoOptions = null) : IAuthService
{
    public async Task<AuthResult> RegisterAsync(
        RegisterRequest request,
        CancellationToken cancellationToken = default)
    {
        var email = NormalizeEmail(request.Email);
        EnsurePasswordIsValid(request.Password);

        if (SyntheticUserIdentity.IsSyntheticEmail(email))
        {
            throw new InvalidOperationException("Reserved synthetic identity domain cannot be registered.");
        }

        var emailAlreadyExists = await dbContext.Users
            .AnyAsync(user => user.NormalizedEmail == email, cancellationToken);

        if (emailAlreadyExists)
        {
            throw new ConflictException("A user with this email already exists.");
        }

        var user = new UserRecord
        {
            Id = Guid.NewGuid(),
            Email = email,
            NormalizedEmail = email,
            PasswordHash = passwordHasher.Hash(request.Password),
            Role = UserRoles.Customer,
            CreatedAt = clock.UtcNow
        };

        dbContext.Users.Add(user);

        var result = IssueTokens(user);

        dbContext.RefreshTokens.Add(CreateRefreshTokenRecord(user.Id, result.RefreshToken, result.RefreshTokenExpiresOn));

        await dbContext.SaveChangesAsync(cancellationToken);

        return result;
    }

    public async Task<AuthResult> LoginAsync(
        LoginRequest request,
        CancellationToken cancellationToken = default)
    {
        var email = NormalizeEmail(request.Email);
        var user = await dbContext.Users
            .SingleOrDefaultAsync(candidate => candidate.NormalizedEmail == email, cancellationToken);

        if (user is null || SyntheticUserIdentity.IsSyntheticUser(user) || !passwordHasher.Verify(request.Password, user.PasswordHash))
        {
            throw new AuthenticationFailedException("Invalid email or password.");
        }

        if (demoOptions?.Value.Enabled == true
            && !string.Equals(user.Role, UserRoles.Admin, StringComparison.OrdinalIgnoreCase))
        {
            throw new AuthenticationFailedException("Invalid email or password.");
        }

        var result = IssueTokens(user);

        dbContext.RefreshTokens.Add(CreateRefreshTokenRecord(user.Id, result.RefreshToken, result.RefreshTokenExpiresOn));

        await dbContext.SaveChangesAsync(cancellationToken);

        return result;
    }

    public async Task<AuthResult> RefreshAsync(
        RefreshTokenRequest request,
        CancellationToken cancellationToken = default)
    {
        var tokenHash = refreshTokenProtector.Hash(request.RefreshToken);
        await using var transaction = await dbContext.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted, cancellationToken);
        var refreshToken = await dbContext.RefreshTokens
            .AsNoTracking()
            .Include(token => token.User)
            .SingleOrDefaultAsync(token => token.TokenHash == tokenHash, cancellationToken);

        if (refreshToken is null || SyntheticUserIdentity.IsSyntheticUser(refreshToken.User) || !refreshToken.IsActive(clock.UtcNow))
        {
            throw new AuthenticationFailedException("Refresh token is invalid or expired.");
        }

        if (demoOptions?.Value.Enabled == true
            && !string.Equals(refreshToken.User.Role, UserRoles.Admin, StringComparison.OrdinalIgnoreCase))
        {
            throw new AuthenticationFailedException("Refresh token is invalid or expired.");
        }

        var result = IssueTokens(refreshToken.User);
        var successorHash = refreshTokenProtector.Hash(result.RefreshToken);
        var now = clock.UtcNow;

        // PostgreSQL rechecks this predicate after a concurrent updater commits.
        // Keep consumption and successor persistence in the same transaction.
        var consumed = await dbContext.RefreshTokens
            .Where(token => token.Id == refreshToken.Id
                && token.RevokedOn == null && token.ExpiresOn > now)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(token => token.RevokedOn, now)
                .SetProperty(token => token.ReplacedByTokenHash, successorHash), cancellationToken);
        if (consumed != 1)
        {
            throw new AuthenticationFailedException("Refresh token is invalid or expired.");
        }

        dbContext.RefreshTokens.Add(CreateRefreshTokenRecord(
            refreshToken.UserId,
            result.RefreshToken,
            result.RefreshTokenExpiresOn));

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return result;
    }

    public async Task LogoutAsync(
        RefreshTokenRequest request,
        CancellationToken cancellationToken = default)
    {
        var tokenHash = refreshTokenProtector.Hash(request.RefreshToken);
        var refreshToken = await dbContext.RefreshTokens
            .SingleOrDefaultAsync(token => token.TokenHash == tokenHash, cancellationToken);

        if (refreshToken is not null && refreshToken.RevokedOn is null)
        {
            refreshToken.RevokedOn = clock.UtcNow;
            await dbContext.SaveChangesAsync(cancellationToken);
        }
    }

    private AuthResult IssueTokens(UserRecord user)
    {
        var options = jwtOptions.Value;
        var accessTokenExpiresOn = clock.UtcNow.AddMinutes(options.AccessTokenMinutes);
        var refreshTokenExpiresOn = clock.UtcNow.AddDays(options.RefreshTokenDays);

        return new AuthResult(
            user.Id,
            user.Email,
            user.Role,
            JwtTokenFactory.Create(user, options, accessTokenExpiresOn),
            accessTokenExpiresOn,
            refreshTokenProtector.Generate(),
            refreshTokenExpiresOn);
    }

    private RefreshTokenRecord CreateRefreshTokenRecord(
        Guid userId,
        string refreshToken,
        DateTimeOffset expiresOn)
    {
        return new RefreshTokenRecord
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            TokenHash = refreshTokenProtector.Hash(refreshToken),
            CreatedAt = clock.UtcNow,
            ExpiresOn = expiresOn
        };
    }

    private static string NormalizeEmail(string email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            throw new ArgumentException("Email is required.", nameof(email));
        }

        return email.Trim().ToLowerInvariant();
    }

    private static void EnsurePasswordIsValid(string password)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length < 8)
        {
            throw new ArgumentException("Password must contain at least 8 characters.", nameof(password));
        }
    }
}

