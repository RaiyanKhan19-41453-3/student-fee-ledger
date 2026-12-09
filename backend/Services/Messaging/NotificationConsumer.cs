using System.Text.Json;
using Ledger.Data;
using Ledger.Hubs;
using Ledger.Models;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Ledger.Services.Messaging;

/// <summary>
/// Consumes ledger events, dedupes them with an inbox row and projects a
/// queued notification. Commit before ack; bounded retries with backoff;
/// poison messages go to the dead queue instead of looping forever.
/// </summary>
public sealed class NotificationConsumer(IServiceScopeFactory scopes, RabbitConnection rabbit,
    IConfiguration config, IHubContext<LedgerHub> hub, ILogger<NotificationConsumer> logger) : BackgroundService
{
    int MaxRetries => int.TryParse(config["Messaging:MaxRetries"], out var n) ? n : 5;
    int RetryBaseSeconds => int.TryParse(config["Messaging:RetryBaseSeconds"], out var n) ? n : 5;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (!rabbit.Enabled)
        {
            logger.LogInformation("RabbitMQ not configured; consumer disabled");
            return;
        }
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var conn = await rabbit.GetAsync(ct);
                if (conn is null) { await Task.Delay(2000, ct); continue; }
                // Redeclare on every new connection (fresh/replaced broker):
                // consuming from a missing queue would just throw and loop.
                await RabbitTopology.EnsureDeclaredAsync(conn, ct);
                await using var ch = await conn.CreateChannelAsync(cancellationToken: ct);
                // Separate confirm channel for retry/dead-letter publishing: the
                // original message is acked only after the replacement publish is
                // positively confirmed and routed (see ConfirmedPublish).
                var confirmOptions = new CreateChannelOptions(
                    publisherConfirmationsEnabled: true,
                    publisherConfirmationTrackingEnabled: true);
                await using var confirmChannel = await conn.CreateChannelAsync(confirmOptions, ct);
                using var publishGate = new SemaphoreSlim(1, 1);
                await ch.BasicQosAsync(0, 10, false, ct);
                var consumer = new AsyncEventingBasicConsumer(ch);
                consumer.ReceivedAsync += (_, ea) => HandleAsync(ch, confirmChannel, publishGate, ea, ct);
                await ch.BasicConsumeAsync(RabbitNames.NotificationQueue, autoAck: false, consumer, ct);
                // Wait in slices while the connection lives. Parking forever here
                // (the previous shape) strands the consumer after a broker
                // replacement: client-library recovery cannot restore a consumer
                // whose queue did not exist at reconnect time, and this loop
                // would never re-run setup. Dropping to the outer loop on a dead
                // connection redeclares topology and re-consumes explicitly.
                while (!ct.IsCancellationRequested && conn.IsOpen)
                {
                    try { await Task.Delay(TimeSpan.FromSeconds(5), ct); }
                    catch (OperationCanceledException) { break; }
                }
                if (!ct.IsCancellationRequested)
                    logger.LogWarning("Consumer connection lost; setting up consumption again");
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Consumer connection failed; retrying");
                try { await Task.Delay(2000, ct); } catch (OperationCanceledException) { break; }
            }
        }
    }

    async Task HandleAsync(IChannel channel, IChannel confirmChannel, SemaphoreSlim publishGate, BasicDeliverEventArgs ea, CancellationToken ct)
    {
        var id = ea.BasicProperties.MessageId ?? "";
        var type = ea.BasicProperties.Type ?? "";
        var retry = RetryCount(ea.BasicProperties);
        try
        {
            if (id.Length == 0) throw new InvalidOperationException("Message has no MessageId");
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LedgerDbContext>();

            if (await db.Inbox.AnyAsync(x => x.Id == id && x.Consumer == RabbitNames.Consumer, ct))
            {
                await channel.BasicAckAsync(ea.DeliveryTag, false, ct);   // duplicate
                return;
            }

            var branchId = await ProjectAsync(db, type, ea.Body, id, ct);
            db.Inbox.Add(new InboxEvent { Id = id, Consumer = RabbitNames.Consumer });
            await db.SaveChangesAsync(ct);            // projection + dedupe record together
            await channel.BasicAckAsync(ea.DeliveryTag, false, ct);
            LedgerMetrics.EventsConsumed.Add(1);
            if (branchId is not null)
            {
                // Best effort: the browser refetches authoritative data anyway.
                try { await hub.Clients.Group(LedgerHub.BranchGroup(branchId)).SendAsync("ledger.changed", new { kind = type, branchId }, ct); }
                catch (Exception ex) { logger.LogDebug(ex, "SignalR broadcast failed for {Branch}", branchId); }
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Handling event {Id} failed (retry {Retry})", id, retry);
            try
            {
                // Publish-before-ack, and the publish must be confirmed+routed:
                // if it throws (broker nack, unroutable return, closed channel),
                // we fall through to the nack below WITHOUT acking, so the
                // original is redelivered/dead-lettered by the queue instead of
                // being lost.
                if (retry >= MaxRetries) await DeadLetterAsync(confirmChannel, publishGate, ea, ex, ct);
                else await RetryAsync(confirmChannel, publishGate, ea, retry + 1, ct);
                await channel.BasicAckAsync(ea.DeliveryTag, false, ct);
            }
            catch (Exception publishEx)
            {
                logger.LogError(publishEx, "Could not confirmed-publish retry/dead-letter for {Id}; nacking original without ack", id);
                try { await channel.BasicNackAsync(ea.DeliveryTag, false, requeue: false, ct); }
                catch (Exception nackEx) { logger.LogWarning(nackEx, "Nack also failed for {Id} (channel/connection likely down; broker will requeue on disconnect)", id); }
            }
        }
    }

    static async Task<string?> ProjectAsync(LedgerDbContext db, string type, ReadOnlyMemory<byte> body, string eventId, CancellationToken ct)
    {
        if (type is not ("PaymentReceived" or "PaymentReversed")) return null;   // routed, not interesting
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        // Old outbox rows used PascalCase for some fields; accept both.
        var enrollmentId = Str(root, "studentId", "StudentId");
        if (string.IsNullOrEmpty(enrollmentId)) return null;

        var enrollment = await db.Enrollments.AsNoTracking().FirstOrDefaultAsync(e => e.Id == enrollmentId, ct);
        if (enrollment is null) return null;

        var amount = Num(root, "amount", "Amount");
        var receipt = Str(root, "receiptNo", "ReceiptNo") ?? "";
        var message = type == "PaymentReceived"
            ? $"Payment of TK {amount} received. Receipt {receipt}."
            : $"Payment of TK {amount} reversed. Receipt {receipt}.";

        db.Notifications.Add(new Notification
        {
            Id = "nt_" + Guid.NewGuid().ToString("N"),
            EventId = eventId,
            Mobile = enrollment.Mobile,
            Message = message,
        });
        return Str(root, "branchId", "BranchId");
    }

    static string? Str(JsonElement root, params string[] names)
    {
        foreach (var n in names)
            if (root.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String) return v.GetString();
        return null;
    }

    static long Num(JsonElement root, params string[] names)
    {
        foreach (var n in names)
            if (root.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number) return v.GetInt64();
        return 0;
    }

    async Task RetryAsync(IChannel channel, SemaphoreSlim gate, BasicDeliverEventArgs ea, int retry, CancellationToken ct)
    {
        var props = Copy(ea.BasicProperties, RetryBaseSeconds * (1 << (retry - 1)));
        props.Headers ??= new Dictionary<string, object?>();
        props.Headers["x-retry"] = retry;
        await ConfirmedPublish.PublishConfirmedAsync(channel, gate,
            RabbitNames.RetryExchange, RabbitNames.RetryRoutingKey, props, ea.Body, logger, ct);
    }

    async Task DeadLetterAsync(IChannel channel, SemaphoreSlim gate, BasicDeliverEventArgs ea, Exception ex, CancellationToken ct)
    {
        var props = Copy(ea.BasicProperties);
        props.Headers ??= new Dictionary<string, object?>();
        props.Headers["x-error"] = ex.Message.Length > 500 ? ex.Message[..500] : ex.Message;
        await ConfirmedPublish.PublishConfirmedAsync(channel, gate,
            RabbitNames.DeadExchange, RabbitNames.DeadRoutingKey, props, ea.Body, logger, ct);
    }

    static BasicProperties Copy(IReadOnlyBasicProperties src, int? expirationSeconds = null) => new()
    {
        MessageId = src.MessageId,
        Type = src.Type,
        CorrelationId = src.CorrelationId,
        ContentType = src.ContentType,
        ContentEncoding = src.ContentEncoding,
        DeliveryMode = src.DeliveryMode,
        Timestamp = src.Timestamp,
        Headers = src.Headers is null ? null : new Dictionary<string, object?>(src.Headers),
        Expiration = expirationSeconds is null ? null : (expirationSeconds.Value * 1000).ToString(),
    };

    static int RetryCount(IReadOnlyBasicProperties props)
    {
        if (props.Headers is null || !props.Headers.TryGetValue("x-retry", out var v) || v is null) return 0;
        return v switch
        {
            int i => i,
            long l => (int)l,
            byte[] bytes => int.TryParse(System.Text.Encoding.UTF8.GetString(bytes), out var n) ? n : 0,
            _ => 0,
        };
    }
}
