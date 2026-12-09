using System.Text;
using Ledger.Data;
using Ledger.Models;
using Microsoft.EntityFrameworkCore;
using static Ledger.Services.LedgerHelpers;
using RabbitMQ.Client;

namespace Ledger.Services.Messaging;

/// <summary>
/// Claim-and-lease outbox publisher. Claiming happens in a short transaction
/// (rows stamped with a lease, committed immediately); publishing to RabbitMQ
/// then happens with **no database transaction or row locks held**, and each
/// result is recorded in its own short SaveChanges. A crash between broker
/// confirm and marking published lets the lease expire (2 minutes) and the
/// event is republished: at-least-once, consumers dedupe by event id.
/// After 5 failed attempts an event is terminally dead-lettered in place
/// (visible via /ops/outbox/dead-letters, metric counter, replay resets it
/// with its original id) instead of being silently abandoned by the query.
/// </summary>
public sealed class OutboxPublisher(IServiceScopeFactory scopes, RabbitConnection rabbit, ILogger<OutboxPublisher> logger)
    : BackgroundService
{
    static readonly TimeSpan LeaseDuration = TimeSpan.FromMinutes(2);
    const int MaxAttempts = 5;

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

        // ---- claim (short transaction, committed before any network call) ----
        var now = DateTime.UtcNow;
        List<OutboxEvent> claimed;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            var outboxTable = QuotedTable<OutboxEvent>(db);
            // EF1003 suppressed deliberately: the only interpolated value is the
            // EF-metadata table identifier (never user input); identifiers cannot
            // be bound as parameters, and the rest of the SQL is constant. The
            // lease cutoff IS a bound parameter ({0}).
#pragma warning disable EF1003
            claimed = await db.Outbox.FromSqlRaw(
                $"SELECT * FROM {outboxTable} WHERE \"Published\" = false AND \"Attempts\" < 5 " +
                "AND (\"LeaseUntil\" IS NULL OR \"LeaseUntil\" < {0}) " +
                "ORDER BY \"CreatedAt\", \"Id\" FOR UPDATE SKIP LOCKED LIMIT 20", now).ToListAsync(ct);
#pragma warning restore EF1003
            foreach (var ev in claimed) ev.LeaseUntil = now.Add(LeaseDuration);
            if (claimed.Count > 0) await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        if (claimed.Count == 0) return;

        // ---- publish (no transaction or locks held) ----
        var channelOptions = new CreateChannelOptions(
            publisherConfirmationsEnabled: true,
            publisherConfirmationTrackingEnabled: true);
        await using var channel = await conn.CreateChannelAsync(channelOptions, ct);
        using var gate = new SemaphoreSlim(1, 1);

        var stop = false;
        var leasesToRelease = false;
        foreach (var ev in claimed)
        {
            if (stop)
            {
                ev.LeaseUntil = null;   // unattempted this cycle: release claim
                leasesToRelease = true;
                continue;
            }
            try
            {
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
                await ConfirmedPublish.PublishConfirmedAsync(
                    channel, gate, RabbitNames.Exchange, RoutingKey(ev.Type), props,
                    Encoding.UTF8.GetBytes(ev.Payload), logger, ct);

                ev.Published = true;
                ev.PublishedAt = DateTime.UtcNow;
                ev.LastError = null;
                ev.LeaseUntil = null;
                await db.SaveChangesAsync(ct);
                LedgerMetrics.EventsPublished.Add(1);
            }
            catch (Exception ex)
            {
                ev.Attempts++;
                ev.LastError = ex.Message.Length > 500 ? ex.Message[..500] : ex.Message;
                ev.LeaseUntil = null;
                if (ev.Attempts >= MaxAttempts)
                {
                    ev.DeadLetteredAt = DateTime.UtcNow;
                    LedgerMetrics.OutboxDeadLettered.Add(1);
                    logger.LogError(ex,
                        "Outbox event {Id} ({Type}) exhausted {Attempts} attempts and is dead-lettered; replay via POST /ops/outbox/{Id}/replay",
                        ev.Id, ev.Type, ev.Attempts, ev.Id);
                }
                else
                {
                    logger.LogWarning(ex, "Publishing event {Id} failed (attempt {Attempts})", ev.Id, ev.Attempts);
                }
                await db.SaveChangesAsync(ct);
                stop = true;   // broker trouble: leave the rest for the next cycle (leases released below)
            }
        }
        if (leasesToRelease) await db.SaveChangesAsync(ct);
    }

    static string RoutingKey(string type) => type switch
    {
        "PaymentReceived" => "payment.recorded",
        "PaymentReversed" => "payment.reversed",
        "EnrollmentCreated" => "enrollment.created",
        _ => "event",
    };
}
