// <copyright file="LocalPortProbe.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Net.Sockets;

/// <summary>Looks whether a program listens on a port of this computer.</summary>
/// <remarks>A connection which reached itself counts as closed (<see cref="HNMO.Network.SelfConnection"/>).</remarks>
internal static class LocalPortProbe
{
    /// <summary>Connects once to a port.</summary>
    /// <param name="host">The host.</param>
    /// <param name="port">The port.</param>
    /// <param name="timeout">How long to wait for an answer.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c> when a program listens there.</returns>
    public static async Task<bool> IsOpenAsync(string host, int port, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var client = new TcpClient();
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        attempt.CancelAfter(timeout);
        try
        {
            await client.ConnectAsync(host, port, attempt.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
        catch (SocketException)
        {
            return false;
        }

        return !HNMO.Network.SelfConnection.Reset(client.Client);
    }
}
