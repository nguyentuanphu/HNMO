// <copyright file="AcceptEventArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

using System.ComponentModel;
using System.Net;
using System.Net.Sockets;

/// <summary>
/// Event arguments passed during socket and resolved-endpoint admission checks.
/// Supports thread-safe one-shot cleanup registration.
/// </summary>
public sealed class ClientAcceptingEventArgs : CancelEventArgs
{
    private readonly object sync = new();
    private List<Action>? cleanups;
    private bool sealedState;
    private bool cleanupsExecuted;

    /// <summary>Initializes a new instance of the <see cref="ClientAcceptingEventArgs"/> class.</summary>
    /// <param name="acceptingSocket">Accepted TCP socket.</param>
    /// <param name="remoteEndPoint">Resolved remote endpoint (may differ from socket peer on bridge listeners).</param>
    public ClientAcceptingEventArgs(Socket acceptingSocket, EndPoint? remoteEndPoint = null)
    {
        ArgumentNullException.ThrowIfNull(acceptingSocket);
        this.AcceptingSocket = acceptingSocket;
        this.RemoteEndPoint = remoteEndPoint ?? acceptingSocket.RemoteEndPoint;
    }

    /// <summary>Gets the accepted raw socket.</summary>
    public Socket AcceptingSocket { get; }

    /// <summary>Gets the resolved client endpoint.</summary>
    public EndPoint? RemoteEndPoint { get; }

    /// <summary>
    /// Registers a cleanup callback executed exactly once on disconnect or listener rejection.
    /// Executes immediately if already sealed/released.
    /// </summary>
    /// <param name="cleanup">Cleanup action.</param>
    public void RegisterCleanup(Action cleanup)
    {
        ArgumentNullException.ThrowIfNull(cleanup);
        var runImmediately = false;
        lock (this.sync)
        {
            if (this.cleanupsExecuted)
            {
                runImmediately = true;
            }
            else if (this.sealedState)
            {
                runImmediately = true;
            }
            else
            {
                this.cleanups ??= new List<Action>();
                this.cleanups.Add(cleanup);
            }
        }

        if (runImmediately)
        {
            InvokeSafely(cleanup);
        }
    }

    /// <summary>Prevents further deferred registrations while keeping queued cleanups ready.</summary>
    internal void Seal()
    {
        lock (this.sync)
        {
            this.sealedState = true;
        }
    }

    /// <summary>Transfers registered cleanups out so a connection owns their single execution.</summary>
    /// <returns>Detached cleanup delegates, or <see langword="null"/> if none.</returns>
    internal List<Action>? DetachCleanups()
    {
        lock (this.sync)
        {
            this.sealedState = true;
            var list = this.cleanups;
            this.cleanups = null;
            return list;
        }
    }

    /// <summary>Executes all registered cleanups exactly once, swallowing exceptions.</summary>
    internal void ExecuteCleanups()
    {
        List<Action>? toRun;
        lock (this.sync)
        {
            this.sealedState = true;
            if (this.cleanupsExecuted)
            {
                return;
            }

            this.cleanupsExecuted = true;
            toRun = this.cleanups;
            this.cleanups = null;
        }

        if (toRun is null)
        {
            return;
        }

        foreach (var cleanup in toRun)
        {
            InvokeSafely(cleanup);
        }
    }

    private static void InvokeSafely(Action action)
    {
        try
        {
            action();
        }
        catch
        {
            // Cleanup callbacks must never propagate exceptions during teardown.
        }
    }
}

/// <summary>
/// Event arguments carrying a fully initialized accepted connection.
/// </summary>
public sealed class ClientAcceptedEventArgs : EventArgs
{
    /// <summary>Initializes a new instance of the <see cref="ClientAcceptedEventArgs"/> class.</summary>
    /// <param name="acceptedConnection">The accepted connection.</param>
    public ClientAcceptedEventArgs(IConnection acceptedConnection)
    {
        ArgumentNullException.ThrowIfNull(acceptedConnection);
        this.AcceptedConnection = acceptedConnection;
    }

    /// <summary>Gets the accepted connection.</summary>
    public IConnection AcceptedConnection { get; }
}
