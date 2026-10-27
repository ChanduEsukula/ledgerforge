namespace Banking.Domain.Ledger;

public static class UsdMinorUnits
{
    public static long FromDecimal(decimal amount)
    {
        if (amount <= 0m)
        {
            throw new ArgumentOutOfRangeException(
                nameof(amount), "Amount must be positive.");
        }

        return ConvertValidatedDecimal(amount);
    }

    public static long FromNonNegativeDecimal(decimal amount)
    {
        if (amount < 0m)
        {
            throw new ArgumentOutOfRangeException(
                nameof(amount), "Amount cannot be negative.");
        }

        return ConvertValidatedDecimal(amount);
    }

    public static decimal ToDecimal(long minorUnits) => minorUnits / 100m;

    private static long ConvertValidatedDecimal(decimal amount)
    {
        if (amount > long.MaxValue / 100m)
        {
            throw new ArgumentOutOfRangeException(
                nameof(amount), "Amount exceeds supported ledger range.");
        }

        var cents = amount * 100m;

        if (cents != decimal.Truncate(cents))
        {
            throw new ArgumentException(
                "Amount cannot contain fractional cents.", nameof(amount));
        }

        return checked((long)cents);
    }
}
