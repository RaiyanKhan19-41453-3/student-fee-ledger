using Hangfire;
using Ledger.Data;
using Microsoft.EntityFrameworkCore;

namespace Ledger.Services;

/// <summary>
/// Recurring operational work owned by Hangfire. Every job is idempotent and
/// safe to run on several instances.
/// </summary>
public sealed class MaintenanceJobs(LedgerDbContext db, ILogger<MaintenanceJobs> logger)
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

    [DisableConcurrentExecution(timeoutInSeconds: 300)]
    public async Task PurgeNotifications()
    {
        var cutoff = DateTime.UtcNow.AddDays(-30);
        await db.Notifications.Where(n => n.CreatedAt < cutoff).ExecuteDeleteAsync();
    }
}
