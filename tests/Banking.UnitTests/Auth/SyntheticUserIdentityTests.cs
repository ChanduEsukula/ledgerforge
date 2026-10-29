using Banking.Infrastructure.Auth;
using FluentAssertions;

namespace Banking.UnitTests.Auth;

public sealed class SyntheticUserIdentityTests
{
    [Theory]
    [InlineData("paysim-123-c123@paysim.ledgerforge.invalid", true)]
    [InlineData("alice@ledgerforge.invalid", true)]
    [InlineData("bob@test.invalid", true)]
    [InlineData("alice@example.com", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsSyntheticEmail_ValidatesCorrectly(string? email, bool expected)
    {
        SyntheticUserIdentity.IsSyntheticEmail(email).Should().Be(expected);
    }

    [Theory]
    [InlineData("SYNTHETIC_DISABLED$123456", true)]
    [InlineData("PBKDF2$100000$salt$key", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsSyntheticPasswordHash_ValidatesCorrectly(string? hash, bool expected)
    {
        SyntheticUserIdentity.IsSyntheticPasswordHash(hash).Should().Be(expected);
    }

    [Fact]
    public void CreatePaySimParticipantUser_SetsExpectedProperties()
    {
        var batchId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var user = SyntheticUserIdentity.CreatePaySimParticipantUser(batchId, "C123456789", now);

        user.Id.Should().NotBeEmpty();
        user.Email.Should().Be($"paysim-{batchId:N}-c123456789@paysim.ledgerforge.invalid");
        user.NormalizedEmail.Should().Be(user.Email);
        user.PasswordHash.Should().StartWith("SYNTHETIC_DISABLED$");
        user.Role.Should().Be("Customer");
        user.CreatedAt.Should().Be(now);
        SyntheticUserIdentity.IsSyntheticUser(user).Should().BeTrue();
    }
}
