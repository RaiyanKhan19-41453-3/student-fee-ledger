using Hangfire;
using Ledger.Data;
using Microsoft.EntityFrameworkCore;

namespace Ledger.Services;

/// <summary>
/// Recurring operational work owned by Hangfire. Every job is idempotent,
/// safe to run on several instances (DisableConcurrentExecution distributed
/// lock), bounded-retry (AutomaticRetry), observable (structured logs +
/// metrics), and cancellation-aware: Hangfire passes a token linked to job
/// cancellation, which is propagated into EF and the notification sender.
/// Event delivery stays RabbitMQ's job; these jobs only do housekeeping.
/// </summary>
public sealed class MaintenanceJobs(LedgerDbContext db, INotificationSender sender, ILogger<MaintenanceJobs> logger)
{
    [DisableConcurrentExecution(timeoutInSeconds: 300)]
    [AutomaticRetry(Attempts = 3)]
    public async Task PurgeOutbox(CancellationToken ct = default)
    {
        var cutoff = DateTime.UtcNow.AddDays(-7);
        // Terminal dead-letters are deliberately NOT purged here: they stay
        // visible/operable (see /ops/outbox/dead-letters) until replayed.
        var removed = await db.Outbox.Where(o => o.Published && o.CreatedAt < cutoff).ExecuteDeleteAsync(ct);
        if (removed > 0) logger.LogInformation("Purged {Count} published outbox events", removed);
    }

    [DisableConcurrentExecution(timeoutInSeconds: 300)]
    [AutomaticRetry(Attempts = 3)]
    public async Task CheckReceiptIntegrity(CancellationToken ct = default)
    {
        // A branch counter must always equal the number of rows for that branch.
        var mismatches = await (from b in db.Branches
                                join c in db.Counters on b.Id equals c.BranchId
                                where c.LastNumber != db.Payments.Count(p => p.BranchId == b.Id)
                                select b.Id).ToListAsync(ct);
        foreach (var branchId in mismatches) LedgerMetrics.ReceiptIntegrityMismatches.Add(1);
        if (mismatches.Count > 0)
            logger.LogError("Receipt counter mismatch for branches {Branches} ({Count} branch(es)); see ledger_receipt_integrity_mismatches_total metric/alert",
                string.Join(",", mismatches), mismatches.Count);
    }

    /// <summary>
    /// Drains the queued-notification backlog through the configured sender.
    /// One bad message never blocks the batch: attempts are counted per row and
    /// a notification is marked Failed only after 5 attempts (then a human
    /// inspects it; the row is retained until the retention purge).
    /// Crash safety: the sender is called BEFORE the row is marked Sent, so a
    /// crash in between re-sends on the next run - implementations must key
    /// provider-side idempotency on Notification.Id (see INotificationSender).
    /// </summary>
    [DisableConcurrentExecution(timeoutInSeconds: 300)]
    [AutomaticRetry(Attempts = 3)]
    public async Task DispatchNotifications(CancellationToken ct = default)
    {
        var pending = await db.Notifications
            .Where(n => n.Status == "Queued")
            .OrderBy(n => n.CreatedAt)
            .Take(50)
            .ToListAsync(ct);
        foreach (var n in pending)
        {
            if (ct.IsCancellationRequested) break;
            try
            {
                await sender.SendAsync(n, ct);
                n.Status = "Sent";
                n.SentAt = DateTime.UtcNow;
                n.LastError = null;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;   // cancelled mid-send: not an attempt, retry next run
            }
            catch (Exception ex)
            {
                n.Attempts++;
                n.LastError = ex.Message.Length > 500 ? ex.Message[..500] : ex.Message;
                if (n.Attempts >= 5)
                {
                    n.Status = "Failed";
                    logger.LogError(ex, "Notification {Id} failed after {Attempts} attempts", n.Id, n.Attempts);
                }
                else
                {
                    logger.LogWarning(ex, "Notification {Id} attempt {Attempts} failed; will retry", n.Id, n.Attempts);
                }
            }
        }
        if (pending.Count > 0) await db.SaveChangesAsync(ct);
    }

    [DisableConcurrentExecution(timeoutInSeconds: 300)]
    [AutomaticRetry(Attempts = 3)]
    public async Task PurgeNotifications(CancellationToken ct = default)
    {
        var cutoff = DateTime.UtcNow.AddDays(-30);
        // Only terminal rows are purged; a still-Queued notification is never
        // silently dropped by housekeeping.
        var removed = await db.Notifications
            .Where(n => n.Status != "Queued" && n.CreatedAt < cutoff)
            .ExecuteDeleteAsync(ct);
        if (removed > 0) logger.LogInformation("Purged {Count} terminal notifications older than 30 days", removed);
    }
}
