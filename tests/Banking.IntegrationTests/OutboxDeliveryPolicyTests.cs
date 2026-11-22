using Banking.Infrastructure;
using Banking.Infrastructure.Outbox;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Banking.IntegrationTests;

public sealed class OutboxDeliveryPolicyTests
{
    [Theory]
    [InlineData("MaxAttempts", "0")]
    [InlineData("MaxAttempts", "invalid")]
    [InlineData("MaxAttempts", "21")]
    [InlineData("LeaseSeconds", "30")]
    [InlineData("MaxRetryDelaySeconds", "0")]
    public void Invalid_delivery_policies_fail_validation_instead_of_silently_defaulting(string key, string value)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Postgres"] = "Host=localhost;Database=unused",
            [$"OutboxDelivery:{key}"] = value
        }).Build();
        var services = new ServiceCollection();
        services.AddInfrastructure(configuration);
        using var provider = services.BuildServiceProvider();
        Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<OutboxDeliveryOptions>>().Value);
    }
}
