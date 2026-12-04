namespace ProductionStarter.IntegrationTests;

// All database tests share one factory and run one at a time, so they never drop each other's database.
[CollectionDefinition("Database")]
public class DatabaseCollection : ICollectionFixture<CustomWebApplicationFactory>
{
}
