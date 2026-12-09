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
        new(o.Id, o.Type, o.Attempts, o.LastError, o.CreatedAt, o.DeadLetteredAt, o.Published);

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
        var ev = await db.Outbox.FirstOrDefaultAsync(o => o.Id == eventId)
                 ?? throw new NotFoundException("Outbox event not found.");
        if (ev.Published)
            throw new ConflictException("ALREADY_PUBLISHED", "This outbox event was already published.");
        if (ev.Attempts < 5)
            throw new ConflictException("NOT_DEAD_LETTERED", "Only terminally failed (5 attempts) events can be replayed.");
        ev.Attempts = 0;
        ev.LastError = null;
        ev.LeaseUntil = null;
        ev.DeadLetteredAt = null;
        await db.SaveChangesAsync();
        logger.LogWarning("Outbox event {Id} ({Type}) manually replayed by an operator; attempts reset, id preserved", ev.Id, ev.Type);
        return Map(ev);
    }
}
