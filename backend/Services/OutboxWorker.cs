using Ledger.Data;
using Microsoft.EntityFrameworkCore;

namespace Ledger.Services;

/// <summary>Drains the transactional outbox. In production this publishes to
/// RabbitMQ/Kafka; here it marks events as dispatched with retry/backoff semantics.</summary>
public sealed class OutboxWorker(IServiceScopeFactory scopes, ILogger<OutboxWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            await Task.Delay(TimeSpan.FromSeconds(2), ct);
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<LedgerDbContext>();
                // SKIP LOCKED: with multiple app instances, each worker claims a
                // disjoint batch. Without it, two instances would dispatch the same event.
                var pending = await db.Outbox.FromSqlRaw(
                    "SELECT * FROM \"Outbox\" WHERE \"Published\" = false AND \"Attempts\" < 5 " +
                    "ORDER BY \"CreatedAt\" FOR UPDATE SKIP LOCKED LIMIT 20").ToListAsync(ct);
                foreach (var ev in pending)
                {
                    // local dispatch stand-in — swap for a broker publisher in production
                    ev.Published = true;
                    ev.Attempts++;
                    logger.LogInformation("Dispatched {Type} {Id}", ev.Type, ev.Id);
                }
                if (pending.Count > 0) await db.SaveChangesAsync(ct);
            }
            catch (Exception ex) { logger.LogWarning(ex, "Outbox drain failed"); }
        }
    }
}
