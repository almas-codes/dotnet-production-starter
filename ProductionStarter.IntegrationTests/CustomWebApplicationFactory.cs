using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ProductionStarter.Features.Outbox;
using ProductionStarter.Infrastructure.Data;

namespace ProductionStarter.IntegrationTests;

public class CustomWebApplicationFactory : WebApplicationFactory<Program>
{
    // Local Postgres. The database is dropped here, and the migrations recreate it at app startup.
    private readonly string _connectionString = "Host=localhost;Port=5432;Database=test_production_starter;Username=postgres;Password=admin;";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // No OTLP collector in tests.
        builder.UseSetting("OpenTelemetry:OtlpEndpoint", "");

        builder.ConfigureTestServices(services =>
        {
            var descriptor = services.SingleOrDefault(d => d.ServiceType == typeof(DbContextOptions<AppDbContext>));
            if (descriptor != null) services.Remove(descriptor);

            services.AddDbContext<AppDbContext>(options =>
            {
                options.UseNpgsql(_connectionString);
            });

            var connectionFactoryDescriptor = services.SingleOrDefault(d => d.ServiceType == typeof(ISqlConnectionFactory));
            if (connectionFactoryDescriptor != null) services.Remove(connectionFactoryDescriptor);

            services.AddScoped<ISqlConnectionFactory>(_ => new TestSqlConnectionFactory(_connectionString));

            // The outbox tests run the publisher themselves, so the background loop must not compete with them.
            var outboxServices = services.Where(d => d.ImplementationType == typeof(OutboxPublisherService)).ToList();
            foreach (var outboxService in outboxServices) services.Remove(outboxService);

            // Start from an empty database. Program.cs applies the migrations after this.
            using var provider = services.BuildServiceProvider();
            using var scope = provider.CreateScope();
            scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.EnsureDeleted();
        });
    }
}
