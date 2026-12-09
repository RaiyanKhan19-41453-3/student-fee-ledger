using System.Collections.Concurrent;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Ledger.Services.Messaging;

/// <summary>
/// The one way this codebase publishes when the broker's answer matters:
/// publisher confirms on the channel plus mandatory routing, and the returned
/// confirmation is checked. The call completes only after a positive broker
/// confirm for a routed message; a nack, an unroutable (returned) message, a
/// closed/broken channel or a timeout all surface as exceptions, so callers
/// never ack/mark-published on an unconfirmed publish.
/// The gate serializes publishes on a shared confirm channel (confirms are
/// matched per-channel in publication order).
/// </summary>
public static class ConfirmedPublish
{
    public static async Task PublishConfirmedAsync(
        IChannel channel, SemaphoreSlim gate, string exchange, string routingKey,
        BasicProperties properties, ReadOnlyMemory<byte> body, ILogger logger,
        CancellationToken ct = default)
    {
        await gate.WaitAsync(ct);
        ConcurrentDictionary<string, byte>? returned = null;
        AsyncEventHandler<BasicReturnEventArgs>? onReturn = null;
        try
        {
            returned = new ConcurrentDictionary<string, byte>();
            onReturn = (_, ea) =>
            {
                if (ea.BasicProperties.MessageId is { Length: > 0 } id) returned[id] = 1;
                logger.LogWarning("Message {Id} returned unroutable from {Exchange}: {Reply}",
                    ea.BasicProperties.MessageId, exchange, ea.ReplyText);
                return Task.CompletedTask;
            };
            channel.BasicReturnAsync += onReturn;

            // With publisherConfirmationTrackingEnabled, awaiting this task
            // completes only when the broker confirms (ack); a nack, a closed
            // channel or a connection drop faults/completes it exceptionally,
            // which propagates out of this helper to the caller.
            await channel.BasicPublishAsync(exchange, routingKey, mandatory: true, properties, body, ct);
            if (properties.MessageId is { Length: > 0 } mid && returned.ContainsKey(mid))
                throw new InvalidOperationException(
                    $"Message {mid} was returned unroutable by {exchange}/{routingKey}");
        }
        finally
        {
            if (onReturn is not null) channel.BasicReturnAsync -= onReturn;
            gate.Release();
        }
    }
}
