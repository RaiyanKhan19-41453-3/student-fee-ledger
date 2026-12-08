using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Ledger.Tests;

/// <summary>
/// Pauses one matching SQL command so a test can interleave a concurrent write
/// deterministically, instead of hoping a race happens.
/// </summary>
public sealed class PauseOnCommand : DbCommandInterceptor
{
    /// <summary>Substring of the command to pause on; cleared after it fires once.</summary>
    public string? Match { get; set; }

    public TaskCompletionSource Hit { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        if (Match is { } match && command.CommandText.Contains(match, StringComparison.OrdinalIgnoreCase))
        {
            Match = null;
            Hit.TrySetResult();
            await Release.Task.WaitAsync(cancellationToken);
        }
        return result;
    }
}
