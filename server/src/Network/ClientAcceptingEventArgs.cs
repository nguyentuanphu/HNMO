// <copyright file="ClientAcceptingEventArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

using System.ComponentModel;
using System.Net;
using System.Net.Sockets;
using System.Threading;

/// <summary>
/// Event args for <see cref="Listener.ClientAccepting"/> which contains the connection of the client.
/// </summary>
public class ClientAcceptingEventArgs : CancelEventArgs
{
    private readonly object _syncRoot = new();
    private List<Action>? _cleanups;
    private int _state; // 0 = collecting, 1 = sealed (no more registrations), 2 = released

    /// <summary>
    /// Initializes a new instance of the <see cref="ClientAcceptingEventArgs"/> class.
    /// </summary>
    /// <param name="socket">The accepting socket.</param>
    public ClientAcceptingEventArgs(Socket socket)
        : this(socket, null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ClientAcceptingEventArgs"/> class.
    /// </summary>
    /// <param name="socket">The accepting socket.</param>
    /// <param name="remoteEndPoint">The resolved remote endpoint (after PROXY header parsing, if any).</param>
    public ClientAcceptingEventArgs(Socket socket, EndPoint? remoteEndPoint)
    {
        this.AcceptingSocket = socket;
        this.RemoteEndPoint = remoteEndPoint ?? socket.RemoteEndPoint;
    }

    /// <summary>
    /// Gets the accepted connection.
    /// </summary>
    public Socket AcceptingSocket { get; }

    /// <summary>
    /// Gets the resolved remote endpoint for this accepted client.
    /// </summary>
    public EndPoint? RemoteEndPoint { get; }

    /// <summary>
    /// Registers an action which gives back what an admission check took for this client (e.g. a counted slot).
    /// It runs exactly once: when the connection is disconnected, or at once when the listener drops the socket
    /// (cancelled, failed, stopped, no subscriber). When the admission is already finished, it runs immediately.
    /// </summary>
    /// <param name="cleanup">The action; exceptions of it are swallowed, so that every registered action runs.</param>
    public void RegisterCleanup(Action cleanup)
    {
        ArgumentNullException.ThrowIfNull(cleanup);
        lock (this._syncRoot)
        {
            if (this._state == 0)
            {
                (this._cleanups ??= new List<Action>()).Add(cleanup);
                return;
            }
        }

        RunSafely(cleanup);
    }

    /// <summary>
    /// Ends the registration phase: later registrations run at once.
    /// </summary>
    internal void Seal()
    {
        lock (this._syncRoot)
        {
            if (this._state == 0)
            {
                this._state = 1;
            }
        }
    }

    /// <summary>
    /// Runs the registered cleanups. Only the first call does it; it never throws.
    /// </summary>
    internal void Release()
    {
        List<Action>? cleanups;
        lock (this._syncRoot)
        {
            if (this._state == 2)
            {
                return;
            }

            this._state = 2;
            cleanups = this._cleanups;
            this._cleanups = null;
        }

        if (cleanups is null)
        {
            return;
        }

        foreach (var cleanup in cleanups)
        {
            RunSafely(cleanup);
        }
    }

    private static void RunSafely(Action cleanup)
    {
        try
        {
            cleanup();
        }
        catch (Exception)
        {
            // a failing cleanup must not stop the others, nor the listener.
        }
    }
}
