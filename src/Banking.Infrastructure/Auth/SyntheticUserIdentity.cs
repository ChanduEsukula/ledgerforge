namespace Banking.Infrastructure.Auth;

public static class SyntheticUserIdentity
{
    public const string SyntheticDomain = "@paysim.ledgerforge.invalid";
    public const string SyntheticPasswordPrefix = "SYNTHETIC_DISABLED$";

    public static bool IsSyntheticEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return false;
        }

        return email.EndsWith(SyntheticDomain, StringComparison.OrdinalIgnoreCase)
            || email.EndsWith("@ledgerforge.invalid", StringComparison.OrdinalIgnoreCase)
            || email.EndsWith(".invalid", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsSyntheticPasswordHash(string? passwordHash)
    {
        if (string.IsNullOrWhiteSpace(passwordHash))
        {
            return false;
        }

        return passwordHash.StartsWith(SyntheticPasswordPrefix, StringComparison.Ordinal);
    }

    public static bool IsSyntheticUser(UserRecord? user)
    {
        if (user is null)
        {
            return false;
        }

        return IsSyntheticEmail(user.Email) || IsSyntheticPasswordHash(user.PasswordHash);
    }

    public static UserRecord CreatePaySimParticipantUser(
        Guid batchId,
        string participantId,
        DateTimeOffset createdAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(participantId);

        var email = $"paysim-{batchId:N}-{participantId.ToLowerInvariant()}{SyntheticDomain}";
        var passwordHash = $"{SyntheticPasswordPrefix}{Guid.NewGuid():N}";

        return new UserRecord
        {
            Id = Guid.NewGuid(),
            Email = email,
            NormalizedEmail = email,
            PasswordHash = passwordHash,
            Role = Application.Auth.UserRoles.Customer,
            CreatedAt = createdAt
        };
    }
}
