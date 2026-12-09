using Microsoft.AspNetCore.SignalR;

namespace Ledger.Hubs;

/// <summary>
/// Non-financial change notifications. Clients join a branch group and receive
/// "something changed"; they then refetch authoritative data from the API.
/// With no login (per the brief) any client can join any branch group; a
/// production deployment would derive the branch from an authenticated user.
/// </summary>
public sealed class LedgerHub : Hub
{
    public static string BranchGroup(string branchId) => "branch:" + branchId;

    public Task SubscribeBranch(string branchId) =>
        Groups.AddToGroupAsync(Context.ConnectionId, BranchGroup(branchId));

    public Task UnsubscribeBranch(string branchId) =>
        Groups.RemoveFromGroupAsync(Context.ConnectionId, BranchGroup(branchId));
}
