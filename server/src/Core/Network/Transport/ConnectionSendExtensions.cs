// <copyright file="ConnectionSendExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

using System.Threading;
using HNMO.Core.PlugIns;

/// <summary>
/// Thread-safe outbound send helpers for <see cref="IConnection"/>.
/// </summary>
public static class ConnectionExtensions
{
    /// <summary>Gets or sets the default flush timeout before disconnecting a slow consumer.</summary>
    public static TimeSpan SendFlushTimeout { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Acquires <see cref="IConnection.OutputLock"/>, invokes <paramref name="packetBuilder"/>, advances safely,
    /// and flushes within <see cref="SendFlushTimeout"/>.
    /// </summary>
    /// <param name="connection">Target connection.</param>
    /// <param name="packetBuilder">Delegate writing the frame into <see cref="IConnection.Output"/> and returning its byte count.</param>
    /// <returns>A task representing the send operation.</returns>
    public static ValueTask SendAsync(this IConnection connection, Func<int> packetBuilder)
        => connection.SendAsync(packetBuilder, SendFlushTimeout);

    /// <summary>
    /// Acquires <see cref="IConnection.OutputLock"/>, builds a frame, advances safely, and flushes within <paramref name="flushTimeout"/>.
    /// </summary>
    /// <param name="connection">Target connection.</param>
    /// <param name="packetBuilder">Frame builder returning bytes written.</param>
    /// <param name="flushTimeout">Timeout applied to lock acquisition and flush.</param>
    /// <returns>A task representing the send operation.</returns>
    public static async ValueTask SendAsync(this IConnection connection, Func<int> packetBuilder, TimeSpan flushTimeout)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(packetBuilder);

        if (!connection.Connected)
        {
            return;
        }

        var timeProvider = (connection as Connection)?.TimeProvider ?? TimeProvider.System;
        using var lockReleaser = await connection.OutputLock.TryLockAsync(flushTimeout, timeProvider).ConfigureAwait(false);
        if (lockReleaser is null)
        {
            QueueDisconnect(connection);
            return;
        }

        if (!connection.Connected)
        {
            return;
        }

        try
        {
            var written = packetBuilder();
            connection.Output.AdvanceSafely(written);

            using var cts = new CancellationTokenSource(flushTimeout, timeProvider);
            var flushResult = await connection.Output.FlushAsync(cts.Token).ConfigureAwait(false);
            if (flushResult.IsCanceled || flushResult.IsCompleted)
            {
                QueueDisconnect(connection);
            }
        }
        catch (OperationCanceledException)
        {
            QueueDisconnect(connection);
        }
        catch (InvalidOperationException)
        {
            // Output pipe completed concurrently.
        }
    }

    private static void QueueDisconnect(IConnection connection)
    {
        ThreadPool.QueueUserWorkItem(
            static target => _ = target.DisconnectAsync(),
            connection,
            preferLocal: false);
    }
}
