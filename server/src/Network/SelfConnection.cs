// <copyright file="SelfConnection.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

using System.Net.Sockets;

/// <summary>Finds a connection to a port of this computer which reached itself instead of a program.</summary>
/// <remarks>
/// Linux may pick the very port that is asked as the connection's own port. While nothing listens there, the connection
/// then reaches itself and looks open, and it keeps the port from the server which is about to open it.
/// </remarks>
public static class SelfConnection
{
    /// <summary>Resets a connection which reached itself, so that the port is free again at once.</summary>
    /// <param name="socket">The connected socket.</param>
    /// <returns><c>true</c> when it was one; it is closed then.</returns>
    public static bool Reset(Socket socket)
    {
        try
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
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
        {
            // The other side has closed the connection already: there was a program.
            return false;
        }
    }
}
