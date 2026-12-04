using FluentAssertions;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ProductionStarter.Core.Entities;
using ProductionStarter.Core.Events;
using ProductionStarter.Features.Outbox;
using ProductionStarter.Infrastructure.Data;
using System.Text.Json;

namespace ProductionStarter.IntegrationTests;

[Collection("Database")]
public class OutboxPublisherTests
{
    private readonly CustomWebApplicationFactory _factory;

    public OutboxPublisherTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task TwoPublishersRunningTogether_PublishEachMessageExactlyOnce()
    {
        // Arrange
        var outboxIds = await SeedOutboxAsync(count: 100);
        var recorder = new RecordingPublisher();

        // Act: two instances drain the same outbox table at the same time
        await Task.WhenAll(DrainAsync(recorder), DrainAsync(recorder));

        // Assert
        var publishedIds = recorder.Published.OfType<OrderCreatedEvent>()
            .Select(e => e.OrderId)
            .ToList();
        var seededOrderIds = await OrderIdsOfAsync(outboxIds);
        publishedIds.Should().Contain(seededOrderIds);
        publishedIds.Count(seededOrderIds.Contains).Should().Be(seededOrderIds.Count);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var rows = await db.OutboxMessages.AsNoTracking().Where(m => outboxIds.Contains(m.Id)).ToListAsync();
        rows.Should().HaveCount(outboxIds.Count);
        rows.Should().AllSatisfy(m => m.ProcessedOnUtc.Should().NotBeNull());
    }

    [Fact]
    public async Task FailedPublish_RecordsErrorAndLeavesMessageUnprocessed()
    {
        // Arrange
        var messageId = Guid.NewGuid();
        using (var seedScope = _factory.Services.CreateScope())
        {
            var seedDb = seedScope.ServiceProvider.GetRequiredService<AppDbContext>();
            seedDb.OutboxMessages.Add(new OutboxMessage
            {
                Id = messageId,
                Type = "NoSuchEvent",
                Content = "{}",
                OccurredOnUtc = DateTime.UtcNow
            });
            await seedDb.SaveChangesAsync();
        }

        // Act
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await OutboxProcessor.ProcessBatchAsync(db, new RecordingPublisher(), CancellationToken.None);
        }

        // Assert, then remove the poison message so it does not block other tests
        using var assertScope = _factory.Services.CreateScope();
        var assertDb = assertScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var row = await assertDb.OutboxMessages.SingleAsync(m => m.Id == messageId);
        row.ProcessedOnUtc.Should().BeNull();
        row.Error.Should().Contain("NoSuchEvent");

        assertDb.OutboxMessages.Remove(row);
        await assertDb.SaveChangesAsync();
    }

    private async Task<List<Guid>> SeedOutboxAsync(int count)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var messages = Enumerable.Range(0, count).Select(_ => new OutboxMessage
        {
            Id = Guid.NewGuid(),
            Type = nameof(OrderCreatedEvent),
            Content = JsonSerializer.Serialize(new OrderCreatedEvent(Guid.NewGuid())),
            OccurredOnUtc = DateTime.UtcNow
        }).ToList();

        db.OutboxMessages.AddRange(messages);
        await db.SaveChangesAsync();
        return messages.Select(m => m.Id).ToList();
    }

    private async Task<List<Guid>> OrderIdsOfAsync(List<Guid> outboxIds)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var contents = await db.OutboxMessages.AsNoTracking()
            .Where(m => outboxIds.Contains(m.Id))
            .Select(m => m.Content)
            .ToListAsync();
        return contents.Select(c => JsonSerializer.Deserialize<OrderCreatedEvent>(c)!.OrderId).ToList();
    }

    // Each batch gets its own scope, the same way the background service works.
    private async Task DrainAsync(IPublisher publisher)
    {
        int processed;
        do
        {
            using var scope = _factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            processed = await OutboxProcessor.ProcessBatchAsync(db, publisher, CancellationToken.None);
        } while (processed > 0);
    }

    private sealed class RecordingPublisher : IPublisher
    {
        private readonly List<object> _published = new();

        public IReadOnlyList<object> Published
        {
            get { lock (_published) return _published.ToList(); }
        }

        public Task Publish(object notification, CancellationToken cancellationToken = default)
        {
            lock (_published) _published.Add(notification);
            return Task.CompletedTask;
        }

        public Task Publish<TNotification>(TNotification notification, CancellationToken cancellationToken = default)
            where TNotification : INotification
        {
            return Publish((object)notification, cancellationToken);
        }
    }
}
