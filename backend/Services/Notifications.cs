using Ledger.Models;

namespace Ledger.Services;

/// <summary>
/// Sends one queued notification. This is the provider seam: a real SMS/email
/// gateway plugs in here without touching the ledger, the outbox, or RabbitMQ.
/// Delivery contract: dispatch happens <i>before</i> the row is marked Sent, so
/// a crash in between re-sends. Implementations MUST therefore pass
/// <see cref="Notification.Id"/> as the provider-side idempotency key (the same
/// key on every retry of the same row) so the provider dedupes a crash-retry
/// instead of delivering twice. Regular provider failures should throw (the
/// dispatcher counts the attempt); cancellation should surface as
/// <see cref="OperationCanceledException"/>.
/// </summary>
public interface INotificationSender
{
    Task SendAsync(Notification notification, CancellationToken ct = default);
}

/// <summary>
/// Default sender for local/assignment runs: records the would-be message in the
/// structured log. It deliberately claims nothing about delivery - production
/// replaces this with a concrete provider client (see DECISIONS.md).
/// </summary>
public sealed class LogNotificationSender(ILogger<LogNotificationSender> logger) : INotificationSender
{
    public Task SendAsync(Notification notification, CancellationToken ct = default)
    {
        logger.LogInformation("Notification {Id} (provider idempotency key {Id}) to {Mobile}: {Message}",
            notification.Id, notification.Id, notification.Mobile, notification.Message);
        return Task.CompletedTask;
    }
}
