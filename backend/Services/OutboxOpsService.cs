using Ledger.Data;
using Ledger.Dtos;
using Ledger.Models;
using Microsoft.EntityFrameworkCore;

namespace Ledger.Services;

public interface IOpsService
{
    Task<List<OutboxDeadLetterResponse>> GetDeadLettersAsync();
    Task<OutboxDeadLetterResponse> ReplayAsync(string eventId);
}

/// <summary>
/// Operational visibility and controlled replay for terminal outbox failures.
/// A dead-lettered event stays in the table (never silently abandoned and
/// never purged while unpublished) until an operator replays it. Replay
/// resets the attempt counter on the *same row*: the event id is preserved,
/// so republication uses the original MessageId and the consumer's inbox
/// dedupe still applies if the event had in fact been delivered before.
/// </summary>
public sealed class OutboxOpsService(LedgerDbContext db, ILogger<OutboxOpsService> logger) : IOpsService
{
    static OutboxDeadLetterResponse Map(OutboxEvent o) =>
        new(o.Id, o.Type, o.Attempts, o.LastError, o.CreatedAt, o.DeadLetteredAt, o.Published,
            o.ReplayCount, o.LastReplayedAt);

    public async Task<List<OutboxDeadLetterResponse>> GetDeadLettersAsync()
    {
        var rows = await db.Outbox.AsNoTracking()
            .Where(o => !o.Published && o.Attempts >= 5)
            .OrderByDescending(o => o.DeadLetteredAt)
            .ThenBy(o => o.CreatedAt)
            .ToListAsync();
        return rows.Select(Map).ToList();
    }

    public async Task<OutboxDeadLetterResponse> ReplayAsync(string eventId)
    {
        // Atomic conditional reset: exactly one concurrent replay wins; the
        // loser observes Attempts=0 and gets the same conflict a sequential
        // second replay would. Also safe against a live lease: clearing it is
        // an operator override, and the in-flight publisher records its outcome
        // through conditional updates that cannot clobber this reset.
        var updated = await db.Outbox
            .Where(o => o.Id == eventId && !o.Published && o.Attempts >= 5)
            .ExecuteUpdateAsync(s => s
                .SetProperty(o => o.Attempts, 0)
                .SetProperty(o => o.LastError, (string?)null)
                .SetProperty(o => o.LeaseUntil, (DateTime?)null)
                .SetProperty(o => o.DeadLetteredAt, (DateTime?)null)
                .SetProperty(o => o.ReplayCount, o => o.ReplayCount + 1)
                .SetProperty(o => o.LastReplayedAt, DateTime.UtcNow));
        if (updated == 0)
        {
            var existing = await db.Outbox.AsNoTracking().FirstOrDefaultAsync(o => o.Id == eventId)
                           ?? throw new NotFoundException("Outbox event not found.");
            if (existing.Published)
                throw new ConflictException("ALREADY_PUBLISHED", "This outbox event was already published.");
            throw new ConflictException("NOT_DEAD_LETTERED", "Only terminally failed (5 attempts) events can be replayed.");
        }
        var ev = await db.Outbox.AsNoTracking().SingleAsync(o => o.Id == eventId);
        logger.LogWarning("Outbox event {Id} ({Type}) manually replayed by an operator; attempts reset, replay count {ReplayCount}, id preserved",
            ev.Id, ev.Type, ev.ReplayCount);
        return Map(ev);
    }
}
