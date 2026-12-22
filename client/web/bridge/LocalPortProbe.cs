// <copyright file="LocalPortProbe.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Net.Sockets;

/// <summary>Looks whether a program listens on a port of this computer.</summary>
/// <remarks>
/// Linux may pick the very port that is asked as the connection's own port. While nothing listens there, the connection
/// then reaches itself and looks open, and it keeps the port from the game server which is about to open it. Such a
/// connection counts as closed and is reset, so that the port is free again at once.
/// </remarks>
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

        return !ResetWhenConnectedToItself(client.Client);
    }

    /// <summary>Resets a connection which reached itself instead of a program.</summary>
    /// <param name="socket">The connected socket.</param>
    /// <returns><c>true</c> when it was one; it is closed then.</returns>
    public static bool ResetWhenConnectedToItself(Socket socket)
    {
        if (socket.LocalEndPoint is not { } local || !local.Equals(socket.RemoteEndPoint))
        {
            return false;
        }

        // Without the reset the port would stay taken for another minute.
        socket.LingerState = new LingerOption(true, 0);
        socket.Dispose();
        return true;
    }
}
