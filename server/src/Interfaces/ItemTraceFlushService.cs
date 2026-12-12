// <copyright file="ItemTraceFlushService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System.Threading;
using Microsoft.Extensions.Hosting;

/// <summary>
/// Writes the queued K4 trace records when the host stops, so a normal shutdown doesn't lose them. Register it before
/// the game servers: hosted services stop in reverse order, so it stops after them and also flushes what their last
/// saves queued. It waits at most <see cref="Timeout"/>.
/// </summary>
public sealed class ItemTraceFlushService : IHostedService
{
    /// <summary>Gets the longest wait at shutdown.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(8);

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        var pending = ItemTraceRegistry.PendingCount;
        if (pending == 0)
        {
            return;
        }

        if (!await ItemTraceRegistry.FlushAsync(this.Timeout).ConfigureAwait(false))
        {
            ItemTraceRegistry.Report($"K4 item trace: {ItemTraceRegistry.PendingCount} trace records were still queued when the server stopped; they are lost.", null);
        }
    }
}
