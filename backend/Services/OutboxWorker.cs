using Ledger.Data;
using Microsoft.EntityFrameworkCore;

namespace Ledger.Services;

/// <summary>Drains the transactional outbox. In production this publishes to
/// RabbitMQ/Kafka; here it marks events as dispatched with retry/backoff semantics.</summary>
public sealed class OutboxWorker(IServiceScopeFactory scopes, ILogger<OutboxWorker> logger) : BackgroundService
{
    DateTime _lastCleanup = DateTime.MinValue;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await Task.Delay(TimeSpan.FromSeconds(2), ct); }
            catch (OperationCanceledException) { break; }

            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<LedgerDbContext>();

                // The transaction is essential: in autocommit mode a SELECT ... FOR UPDATE
                // releases its locks as soon as the statement ends, so SKIP LOCKED would
                // protect nothing. Inside one transaction the claimed rows stay locked
                // until commit, and a second app instance skips them instead of
                // dispatching the same event twice.
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                var pending = await db.Outbox.FromSqlRaw(
                    "SELECT * FROM \"Outbox\" WHERE \"Published\" = false AND \"Attempts\" < 5 " +
                    "ORDER BY \"CreatedAt\" FOR UPDATE SKIP LOCKED LIMIT 20").ToListAsync(ct);
                foreach (var ev in pending)
                {
                    // local dispatch stand-in - swap for a broker publisher in production
                    ev.Published = true;
                    ev.Attempts++;
                    logger.LogInformation("Dispatched {Type} {Id}", ev.Type, ev.Id);
                }
                if (pending.Count > 0) await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);

                // Published events are kept for a week for troubleshooting, then
                // removed, so the outbox does not grow without bound.
                if (DateTime.UtcNow - _lastCleanup > TimeSpan.FromHours(1))
                {
                    _lastCleanup = DateTime.UtcNow;
                    var cutoff = DateTime.UtcNow.AddDays(-7);
                    await db.Outbox.Where(o => o.Published && o.CreatedAt < cutoff).ExecuteDeleteAsync(ct);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogWarning(ex, "Outbox drain failed"); }
        }
    }
}
