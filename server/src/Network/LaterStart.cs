// <copyright file="LaterStart.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

using System.Net.Sockets;
using System.Threading;

/// <summary>
/// Starts a server again whose port was still taken when its start gave up, until it runs or is stopped. Without it, the
/// server stayed closed until somebody restarted HNMO, although nothing used the port any more.
/// </summary>
public sealed class LaterStart
{
    private readonly Lock _lock = new();
    private CancellationTokenSource? _current;
    private bool _isPlanned;

    /// <summary>Gets a value indicating whether a start waits for its turn.</summary>
    public bool IsPlanned
    {
        get
        {
            lock (this._lock)
            {
                return this._isPlanned;
            }
        }
    }

    /// <summary>
    /// Determines whether a start failed because something else has the port: another program, or on Windows the system
    /// itself, which reserves ranges of ports and answers "access denied" then.
    /// </summary>
    /// <param name="exception">The exception of the start.</param>
    /// <returns><c>true</c> when the port is taken.</returns>
    public static bool IsPortTaken(Exception exception) => exception is SocketException { SocketErrorCode: SocketError.AddressAlreadyInUse or SocketError.AccessDenied };

    /// <summary>Begins a start. A start which still waits for its turn is dropped, so there is only one at a time.</summary>
    /// <returns>A token which is cancelled when the server is stopped (or started anew) meanwhile.</returns>
    public CancellationToken Begin()
    {
        var source = new CancellationTokenSource(); // not disposed: a stop may cancel it at any moment
        this.Replace(source);
        return source.Token;
    }

    /// <summary>
    /// Begins a start which was planned by <see cref="Schedule"/>, unless the server was stopped or started since then,
    /// also in the moment before.
    /// </summary>
    /// <param name="planned">The token of the start which failed.</param>
    /// <param name="next">The token of the new start.</param>
    /// <returns><c>true</c> when the start may go on.</returns>
    public bool TryBeginAgain(CancellationToken planned, out CancellationToken next)
    {
        var source = new CancellationTokenSource(); // not disposed: a stop may cancel it at any moment
        next = source.Token;
        lock (this._lock)
        {
            if (this._current is null || this._current.Token != planned)
            {
                return false;
            }

            this._current = source;
            this._isPlanned = false;
            return true;
        }
    }

    /// <summary>
    /// Determines whether a newer start has begun. The start of the token must then leave the ports and the state alone,
    /// because they belong to the newer one.
    /// </summary>
    /// <param name="token">The token of a start which was stopped.</param>
    /// <returns><c>true</c> when a newer start has begun.</returns>
    public bool HasNewerStart(CancellationToken token)
    {
        lock (this._lock)
        {
            return this._current is not null && this._current.Token != token;
        }
    }

    /// <summary>Ends the waiting, because the server is stopped.</summary>
    public void Cancel() => this.Replace(null);

    /// <summary>Runs the start again after a while, unless the server is stopped or started before.</summary>
    /// <param name="delay">The time to wait.</param>
    /// <param name="start">The start. It handles its own exceptions and calls this method again when the port is still taken.</param>
    /// <param name="token">The token of the failed start (see <see cref="Begin"/>).</param>
    public void Schedule(TimeSpan delay, Func<ValueTask> start, CancellationToken token)
    {
        lock (this._lock)
        {
            this._isPlanned = this._current is not null && this._current.Token == token;
        }

        _ = RunAsync(delay, start, token);
    }

    private static async Task RunAsync(TimeSpan delay, Func<ValueTask> start, CancellationToken token)
    {
        try
        {
            await Task.Delay(delay, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        await start().ConfigureAwait(false);
    }

    private void Replace(CancellationTokenSource? next)
    {
        CancellationTokenSource? previous;
        lock (this._lock)
        {
            (previous, this._current) = (this._current, next);
            this._isPlanned = false;
        }

        previous?.Cancel();
    }
}
