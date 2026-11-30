namespace Banking.Application.Observability;

public static class PageRequest
{
    public static void Validate(int page, int pageSize)
    {
        if (page < 1 || pageSize is < 1 or > 100 || page > int.MaxValue / pageSize)
            throw new ArgumentException("Page must be positive and pageSize must be between 1 and 100, within supported offset limits.");
    }
}
