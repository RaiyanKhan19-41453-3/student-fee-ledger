using Ledger.Hubs;
using Microsoft.AspNetCore.SignalR;

namespace Ledger.Services;

/// <summary>
/// Best-effort SignalR push after a commit. The message carries no financial
/// data (clients refetch authoritatively). A failure or timeout here must never
/// fail or delay the money operation that already committed, so every path is
/// swallowed and logged at Debug. This direct send complements the RabbitMQ
/// consumer path: with the Redis backplane it reaches clients on other
/// instances even while the broker is down.
/// </summary>
public static class LedgerLive
{
    public static async Task NotifyAsync(IHubContext<LedgerHub>? hub, string? branchId, string kind, ILogger logger)
    {
        if (hub is null || string.IsNullOrWhiteSpace(branchId)) return;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            await hub.Clients.Group(LedgerHub.BranchGroup(branchId))
                .SendAsync("ledger.changed", new { kind, branchId }, cts.Token);
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Live notification failed for {Branch}", branchId);
        }
    }
}
