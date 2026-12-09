using Hangfire;
using Ledger.Data;
using Microsoft.EntityFrameworkCore;

namespace Ledger.Services;

/// <summary>
/// Recurring operational work owned by Hangfire. Every job is idempotent and
/// safe to run on several instances.
/// </summary>
public sealed class MaintenanceJobs(LedgerDbContext db, INotificationSender sender, ILogger<MaintenanceJobs> logger)
{
    [DisableConcurrentExecution(timeoutInSeconds: 300)]
    [AutomaticRetry(Attempts = 3)]
    public async Task PurgeOutbox()
    {
        var cutoff = DateTime.UtcNow.AddDays(-7);
        var removed = await db.Outbox.Where(o => o.Published && o.CreatedAt < cutoff).ExecuteDeleteAsync();
        if (removed > 0) logger.LogInformation("Purged {Count} published outbox events", removed);
    }

    [DisableConcurrentExecution(timeoutInSeconds: 300)]
    public async Task CheckReceiptIntegrity()
    {
        // A branch counter must always equal the number of rows for that branch.
        var mismatches = await (from b in db.Branches
                                join c in db.Counters on b.Id equals c.BranchId
                                where c.LastNumber != db.Payments.Count(p => p.BranchId == b.Id)
                                select b.Id).ToListAsync();
        if (mismatches.Count > 0)
            logger.LogError("Receipt counter mismatch for branches {Branches}", string.Join(",", mismatches));
    }

    /// <summary>
    /// Drains the queued-notification backlog through the configured sender.
    /// One bad message never blocks the batch: attempts are counted per row and
    /// a notification is marked Failed only after 5 attempts (then a human
    /// inspects it; the row is retained until the retention purge).
    /// </summary>
    [DisableConcurrentExecution(timeoutInSeconds: 300)]
    public async Task DispatchNotifications()
    {
        var pending = await db.Notifications
            .Where(n => n.Status == "Queued")
            .OrderBy(n => n.CreatedAt)
            .Take(50)
            .ToListAsync();
        foreach (var n in pending)
        {
            try
            {
                await sender.SendAsync(n);
                n.Status = "Sent";
                n.SentAt = DateTime.UtcNow;
                n.LastError = null;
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
        if (pending.Count > 0) await db.SaveChangesAsync();
    }

    [DisableConcurrentExecution(timeoutInSeconds: 300)]
    public async Task PurgeNotifications()
    {
        var cutoff = DateTime.UtcNow.AddDays(-30);
        await db.Notifications.Where(n => n.CreatedAt < cutoff).ExecuteDeleteAsync();
    }
}
