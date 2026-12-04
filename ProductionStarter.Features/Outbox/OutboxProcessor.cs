using MediatR;
using Microsoft.EntityFrameworkCore;
using ProductionStarter.Core.Entities;
using ProductionStarter.Core.Events;
using ProductionStarter.Infrastructure.Data;
using System.Text.Json;

namespace ProductionStarter.Features.Outbox;

/// <summary>
/// Publishes one batch of unprocessed outbox rows through MediatR.
/// <c>FOR UPDATE SKIP LOCKED</c> lets several instances run at once: each instance locks its own
/// rows, skips rows another instance holds, and so no message is published twice.
/// Delivery is at-least-once: a crash after Publish but before the commit re-publishes the batch.
/// </summary>
public static class OutboxProcessor
{
    public const int BatchSize = 20;

    private static readonly Dictionary<string, Type> EventTypes = typeof(OrderCreatedEvent).Assembly
        .GetTypes()
        .Where(t => t.IsClass && typeof(INotification).IsAssignableFrom(t))
        .ToDictionary(t => t.Name);

    public static async Task<int> ProcessBatchAsync(AppDbContext dbContext, IPublisher publisher, CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        var messages = await dbContext.OutboxMessages
            .FromSqlRaw("""
                SELECT * FROM "OutboxMessages"
                WHERE "ProcessedOnUtc" IS NULL
                ORDER BY "OccurredOnUtc"
                LIMIT {0}
                FOR UPDATE SKIP LOCKED
                """, BatchSize)
            .ToListAsync(cancellationToken);

        foreach (var message in messages)
        {
            try
            {
                await publisher.Publish(Deserialize(message), cancellationToken);
                message.ProcessedOnUtc = DateTime.UtcNow;
                message.Error = null;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Leave the row unprocessed so the next batch retries it.
                message.Error = ex.Message;
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return messages.Count;
    }

    private static object Deserialize(OutboxMessage message)
    {
        if (!EventTypes.TryGetValue(message.Type, out var type))
            throw new InvalidOperationException($"Unknown outbox event type '{message.Type}'.");

        return JsonSerializer.Deserialize(message.Content, type)
            ?? throw new InvalidOperationException($"Outbox message {message.Id} has no content.");
    }
}
