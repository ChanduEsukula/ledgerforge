using Banking.Domain.Ledger;

namespace Banking.UnitTests.Ledger;

public sealed class UsdMinorUnitsTests
{
    [Theory]
    [InlineData("125.75", 12575L)]
    [InlineData("0.01", 1L)]
    [InlineData("10.00", 1000L)]
    public void Should_convert_exact_usd_amounts(
        string input, long expected)
    {
        Assert.Equal(expected,
            UsdMinorUnits.FromDecimal(decimal.Parse(
                input, System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Fact]
    public void Should_reject_fractional_cents()
    {
        Assert.Throws<ArgumentException>(() =>
            UsdMinorUnits.FromDecimal(10.001m));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void Should_reject_nonpositive_amounts(int amount)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            UsdMinorUnits.FromDecimal(amount));
    }

    [Fact]
    public void Should_reject_overflow()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            UsdMinorUnits.FromDecimal(decimal.MaxValue));
    }
}
