namespace Banking.IntegrationTests.Support;

[CollectionDefinition(Name)]
public sealed class OutboxTestCollection : ICollectionFixture<BankingApiFactory>
{
    public const string Name = "Outbox";
}
