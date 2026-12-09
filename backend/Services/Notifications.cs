using Ledger.Models;

namespace Ledger.Services;

/// <summary>
/// Sends one queued notification. This is the provider seam: a real SMS/email
/// gateway plugs in here without touching the ledger, the outbox, or RabbitMQ.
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
        logger.LogInformation("Notification {Id} to {Mobile}: {Message}",
            notification.Id, notification.Mobile, notification.Message);
        return Task.CompletedTask;
    }
}
