// <copyright file="ConnectionExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

/// <summary>
/// Extension methods for <see cref="IConnection"/>.
/// </summary>
public static class ConnectionExtensions
{
    /// <summary>
    /// Gets or sets the maximum duration to wait for an outbound flush before disconnecting a slow consumer.
    /// </summary>
    internal static System.TimeSpan SendFlushTimeout { get; set; } = System.TimeSpan.FromSeconds(5);

    /// <summary>
    /// Sends a message asynchronously.
    /// </summary>
    /// <param name="connection">The connection.</param>
    /// <param name="packetBuilder">The packet builder which writes to the <see cref="IConnection.Output"/> and returns the length of the packet in bytes.</param>
    /// <returns>The value task.</returns>
    public static async ValueTask SendAsync(this IConnection connection, Func<int> packetBuilder)
    {
        if (!connection.Connected)
        {
            return;
        }

        using var timeoutCts = new System.Threading.CancellationTokenSource(SendFlushTimeout);
        try
        {
            using var l = await connection.OutputLock.LockAsync(timeoutCts.Token).ConfigureAwait(false);
            if (!connection.Connected)
            {
                return;
            }

            var length = packetBuilder();
            connection.Output.Advance(length);
            var flushResult = await connection.Output.FlushAsync(timeoutCts.Token).ConfigureAwait(false);
            if (flushResult.IsCompleted || flushResult.IsCanceled)
            {
                _ = System.Threading.Tasks.Task.Run(() => connection.DisconnectAsync().AsTask());
            }
        }
        catch (System.OperationCanceledException) when (timeoutCts.IsCancellationRequested)
        {
            _ = System.Threading.Tasks.Task.Run(() => connection.DisconnectAsync().AsTask());
        }
        catch (System.InvalidOperationException)
        {
            // Output writer may already be completed when disconnecting concurrently.
        }
    }
}