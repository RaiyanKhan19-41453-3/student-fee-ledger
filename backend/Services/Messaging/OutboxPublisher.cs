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
/// result is recorded with a conditional update keyed on the row still being
/// unpublished, so a slow publisher whose lease expired and was reclaimed can
/// never overwrite the winning publisher's outcome with its stale snapshot.
/// A crash between broker confirm and recording lets the lease expire (2
/// minutes) and the event is republished: at-least-once, consumers dedupe.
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

        // Topology first: on a fresh/replaced broker this redeclares before
        // any publish is attempted, so missing-topology failures never burn attempts.
        await RabbitTopology.EnsureDeclaredAsync(conn, ct);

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
        // Detach snapshots: outcomes are recorded by conditional update on the
        // live row, never by writing these (possibly stale) objects back.
        db.ChangeTracker.Clear();

        // ---- publish (no transaction or locks held) ----
        var channelOptions = new CreateChannelOptions(
            publisherConfirmationsEnabled: true,
            publisherConfirmationTrackingEnabled: true);
        await using var channel = await conn.CreateChannelAsync(channelOptions, ct);
        using var gate = new SemaphoreSlim(1, 1);

        var stop = false;
        var remainingIds = new List<string>();
        foreach (var ev in claimed)
        {
            if (stop)
            {
                remainingIds.Add(ev.Id);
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

                if (await RecordPublishedAsync(db, ev.Id, ct))
                    LedgerMetrics.EventsPublished.Add(1);
                // else: another publisher already recorded it (lease expired
                // mid-publish and it was reclaimed): duplicate delivery, the
                // consumer dedupes - nothing to overwrite, by design.
            }
            catch (Exception ex)
            {
                var (attempts, becameDeadLetter) = await RecordFailureAsync(db, ev.Id, ex.Message, ct);
                if (attempts < 0)
                {
                    logger.LogDebug("Publish of {Id} failed but the row was already resolved by another publisher; not overwriting", ev.Id);
                }
                else if (becameDeadLetter)
                {
                    logger.LogError(ex,
                        "Outbox event {Id} ({Type}) exhausted {Attempts} attempts and is dead-lettered; replay via POST /ops/outbox/{Id}/replay",
                        ev.Id, ev.Type, attempts, ev.Id);
                }
                else
                {
                    logger.LogWarning(ex, "Publishing event {Id} failed (attempt {Attempts})", ev.Id, attempts);
                }
                stop = true;   // broker trouble: leave the rest for the next cycle (leases released below)
            }
        }
        if (remainingIds.Count > 0)
        {
            try
            {
                await db.Outbox.Where(o => remainingIds.Contains(o.Id) && !o.Published)
                    .ExecuteUpdateAsync(s => s.SetProperty(o => o.LeaseUntil, (DateTime?)null), CancellationToken.None);
            }
            catch (Exception ex)
            {
                logger.LogDebug(ex, "Releasing leases of unattempted claimed events failed; leases expire at {Lease}", now.Add(LeaseDuration));
            }
        }
    }

    /// <summary>
    /// Marks an event published iff it still is unpublished. Returns false when
    /// another publisher already resolved it (stale-snapshot overwrite guard).
    /// </summary>
    internal static async Task<bool> RecordPublishedAsync(LedgerDbContext db, string id, CancellationToken ct = default)
    {
        var updated = await db.Outbox
            .Where(o => o.Id == id && !o.Published)
            .ExecuteUpdateAsync(s => s
                .SetProperty(o => o.Published, true)
                .SetProperty(o => o.PublishedAt, DateTime.UtcNow)
                .SetProperty(o => o.LastError, (string?)null)
                .SetProperty(o => o.LeaseUntil, (DateTime?)null), ct);
        return updated > 0;
    }

    /// <summary>
    /// Atomically increments the live row's attempt counter and records the
    /// error. Returns (-1, false) when the row was already resolved by another
    /// publisher. On reaching the attempt ceiling the row is stamped
    /// dead-lettered exactly once (the transition the metric counts).
    /// </summary>
    internal static async Task<(int Attempts, bool BecameDeadLettered)> RecordFailureAsync(
        LedgerDbContext db, string id, string error, CancellationToken ct = default)
    {
        var truncated = error.Length > 500 ? error[..500] : error;
        var updated = await db.Outbox
            .Where(o => o.Id == id && !o.Published)
            .ExecuteUpdateAsync(s => s
                .SetProperty(o => o.Attempts, o => o.Attempts + 1)
                .SetProperty(o => o.LastError, truncated)
                .SetProperty(o => o.LeaseUntil, (DateTime?)null), ct);
        if (updated == 0) return (-1, false);

        var attempts = await db.Outbox.AsNoTracking()
            .Where(o => o.Id == id).Select(o => o.Attempts).SingleAsync(ct);
        var becameDeadLetter = false;
        if (attempts >= MaxAttempts)
        {
            var stamped = await db.Outbox
                .Where(o => o.Id == id && !o.Published && o.Attempts >= MaxAttempts && o.DeadLetteredAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(o => o.DeadLetteredAt, DateTime.UtcNow), ct);
            becameDeadLetter = stamped > 0;
            if (becameDeadLetter) LedgerMetrics.OutboxDeadLettered.Add(1);
        }
        return (attempts, becameDeadLetter);
    }

    static string RoutingKey(string type) => type switch
    {
        "PaymentReceived" => "payment.recorded",
        "PaymentReversed" => "payment.reversed",
        "EnrollmentCreated" => "enrollment.created",
        _ => "event",
    };
}
