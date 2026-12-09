using System.Collections.Concurrent;
using System.Text;
using Ledger.Data;
using Ledger.Models;
using Microsoft.EntityFrameworkCore;
using static Ledger.Services.LedgerHelpers;
using RabbitMQ.Client;

namespace Ledger.Services.Messaging;

/// <summary>
/// Claims outbox rows in one PostgreSQL transaction and publishes them to
/// RabbitMQ with publisher confirms and mandatory routing. A row is marked
/// published only after the broker confirmed it. Crash between confirm and
/// commit means it is published again: at-least-once, consumers dedupe.
/// </summary>
public sealed class OutboxPublisher(IServiceScopeFactory scopes, RabbitConnection rabbit, ILogger<OutboxPublisher> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (!rabbit.Enabled)
        {
            logger.LogInformation("RabbitMQ not configured; outbox publisher disabled");
            return;
        }
        while (!ct.IsCancellationRequested)
        {
            try { await Task.Delay(TimeSpan.FromSeconds(1), ct); }
            catch (OperationCanceledException) { break; }
            try { await DrainAsync(ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogWarning(ex, "Outbox publish cycle failed"); }
        }
    }

    async Task DrainAsync(CancellationToken ct)
    {
        var conn = await rabbit.GetAsync(ct);
        if (conn is null) return;

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LedgerDbContext>();
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var outboxTable = QuotedTable<OutboxEvent>(db);
        // EF1003 suppressed deliberately: the only interpolated value is the
        // EF-metadata table identifier (never user input); identifiers cannot
        // be bound as parameters, and the rest of the SQL is constant.
#pragma warning disable EF1003
        var pending = await db.Outbox.FromSqlRaw(
            $"SELECT * FROM {outboxTable} WHERE \"Published\" = false AND \"Attempts\" < 5 " +
            "ORDER BY \"CreatedAt\" FOR UPDATE SKIP LOCKED LIMIT 20").ToListAsync(ct);
#pragma warning restore EF1003
        if (pending.Count == 0)
        {
            await tx.CommitAsync(ct);
            return;
        }

        // Confirms with tracking: awaiting BasicPublishAsync completes only
        // after the broker has confirmed (or returned) the message.
        var channelOptions = new CreateChannelOptions(
            publisherConfirmationsEnabled: true,
            publisherConfirmationTrackingEnabled: true);
        await using var channel = await conn.CreateChannelAsync(channelOptions, ct);
        var returned = new ConcurrentDictionary<string, byte>();
        channel.BasicReturnAsync += (_, ea) =>
        {
            if (ea.BasicProperties.MessageId is { Length: > 0 } id) returned[id] = 1;
            logger.LogWarning("Unroutable event {Id}: {Reply}", ea.BasicProperties.MessageId, ea.ReplyText);
            return Task.CompletedTask;
        };

        foreach (var ev in pending)
        {
            try
            {
                returned.TryRemove(ev.Id, out _);
                var props = new BasicProperties
                {
                    MessageId = ev.Id,
                    Type = ev.Type,
                    CorrelationId = ev.CorrelationId,
                    ContentType = "application/json",
                    DeliveryMode = DeliveryModes.Persistent,
                    Timestamp = new AmqpTimestamp(new DateTimeOffset(ev.CreatedAt).ToUnixTimeSeconds()),
                    Headers = new Dictionary<string, object?> { ["schema-version"] = ev.SchemaVersion },
                };
                await channel.BasicPublishAsync(RabbitNames.Exchange, RoutingKey(ev.Type), mandatory: true,
                    props, Encoding.UTF8.GetBytes(ev.Payload), ct);
                if (returned.ContainsKey(ev.Id))
                    throw new InvalidOperationException("Message was returned as unroutable");

                ev.Published = true;
                ev.PublishedAt = DateTime.UtcNow;
                ev.LastError = null;
                LedgerMetrics.EventsPublished.Add(1);
            }
            catch (Exception ex)
            {
                ev.Attempts++;
                ev.LastError = ex.Message.Length > 500 ? ex.Message[..500] : ex.Message;
                logger.LogWarning(ex, "Publishing event {Id} failed (attempt {Attempts})", ev.Id, ev.Attempts);
                break;   // broker trouble: leave the rest for the next cycle
            }
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    static string RoutingKey(string type) => type switch
    {
        "PaymentReceived" => "payment.recorded",
        "PaymentReversed" => "payment.reversed",
        "EnrollmentCreated" => "enrollment.created",
        _ => "event",
    };
}
