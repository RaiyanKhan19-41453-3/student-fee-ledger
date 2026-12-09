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
        // Claim first (10-minute lease, committed before any send): if this run
        // dies or a second dispatch starts after the 300s distributed-lock
        // timeout, claimed rows are skipped until the lease expires instead of
        // being sent twice concurrently. Each outcome is then committed
        // per-item (with CancellationToken.None - recording a result must not
        // be lost because the job token fired), so a crash re-sends at most
        // the single in-flight message, with the same provider idempotency key.
        var now = DateTime.UtcNow;
        var pending = await db.Notifications
            .Where(n => n.Status == "Queued" && (n.ClaimUntil == null || n.ClaimUntil < now))
            .OrderBy(n => n.CreatedAt)
            .Take(50)
            .ToListAsync(ct);
        if (pending.Count == 0) return;
        foreach (var n in pending) n.ClaimUntil = now.AddMinutes(10);
        await db.SaveChangesAsync(ct);

        foreach (var n in pending)
        {
            if (ct.IsCancellationRequested) break;
            try
            {
                await sender.SendAsync(n, ct);
                n.Status = "Sent";
                n.SentAt = DateTime.UtcNow;
                n.LastError = null;
                n.ClaimUntil = null;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;   // cancelled mid-send: not an attempt, retry next run
            }
            catch (Exception ex)
            {
                n.Attempts++;
                n.LastError = ex.Message.Length > 500 ? ex.Message[..500] : ex.Message;
                n.ClaimUntil = null;   // failed attempts retry promptly next run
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
            // Per-item commit, deliberately not cancellable and outside the
            // try above: a database failure here fails the *job* (Hangfire
            // retry), it is not miscounted as a provider failure.
            await db.SaveChangesAsync(CancellationToken.None);
        }

        // Release claims of anything not attempted (cancellation break):
        // clear the lease so the next run can take it immediately.
        var unclaimed = pending.Where(n => n.Status == "Queued" && n.ClaimUntil != null).ToList();
        if (unclaimed.Count > 0)
        {
            foreach (var n in unclaimed) n.ClaimUntil = null;
            await db.SaveChangesAsync(CancellationToken.None);
        }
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
