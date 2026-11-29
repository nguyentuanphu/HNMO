// <copyright file="Listener.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

using System.IO.Pipelines;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging;
using Pipelines.Sockets.Unofficial;

/// <summary>
/// A tcp listener which automatically creates instances of <see cref="Connection"/>s for accepted clients.
/// </summary>
public class Listener
{
    private const long AcceptErrorLogIntervalMs = 10_000;
    private readonly ILogger _logger;
    private readonly int _port;
    private readonly Func<PipeReader, IPipelinedDecryptor?>? _decryptorCreator;
    private readonly Func<PipeWriter, IPipelinedEncryptor?>? _encryptorCreator;
    private readonly ILoggerFactory _loggerFactory;
    private TcpListener? _clientListener;
    private int _consecutiveAcceptErrors;
    private long _lastAcceptErrorLogTicks;
    private long _suppressedAcceptErrors;

    /// <summary>
    /// Initializes a new instance of the <see cref="Listener" /> class.
    /// </summary>
    /// <param name="port">The port on which the tcp listener should listen to.</param>
    /// <param name="decryptorCreator">The decryptor creator function.</param>
    /// <param name="encryptorCreator">The encryptor creator function.</param>
    /// <param name="loggerFactory">The logger factory.</param>
    public Listener(int port, Func<PipeReader, IPipelinedDecryptor?>? decryptorCreator, Func<PipeWriter, IPipelinedEncryptor?>? encryptorCreator, ILoggerFactory loggerFactory)
    {
        this._port = port;
        this._decryptorCreator = decryptorCreator;
        this._encryptorCreator = encryptorCreator;
        this._loggerFactory = loggerFactory;

        this._logger = this._loggerFactory.CreateLogger<Listener>();
    }

    /// <summary>
    /// Occurs when a client has been accepted by the tcp listener.
    /// </summary>
    public event AsyncEventHandler<ClientAcceptedEventArgs>? ClientAccepted;

    /// <summary>
    /// Occurs when a client has been accepted by the tcp listener, but before a <see cref="Connection"/> is created.
    /// </summary>
    public event AsyncEventHandler<ClientAcceptingEventArgs>? ClientAccepting;

    /// <summary>
    /// Gets a value indicating whether this listener is bound to a specific local port.
    /// </summary>
    public bool IsBound => this._clientListener?.Server.IsBound ?? false;

    /// <summary>
    /// Starts the tcp listener and begins to accept connections.
    /// </summary>
    /// <param name="backlog">The maximum length of the pending connections queue.</param>
    public void Start(int backlog = (int)SocketOptionName.MaxConnections)
    {
        this._clientListener = new TcpListener(IPAddress.Any, this._port);
        this._clientListener.Start(backlog);
        this._clientListener.BeginAcceptSocket(this.OnAccept, null);
    }

    /// <summary>
    /// Stops the tcp listener.
    /// </summary>
    public void Stop()
    {
        this._clientListener?.Stop();
    }

    /// <summary>
    /// Gets the delay before the next accept is armed after <paramref name="consecutiveErrors"/> failed accepts in a row.
    /// </summary>
    /// <param name="consecutiveErrors">The number of failed accepts in a row.</param>
    /// <returns>The delay, which is zero for the first error and then grows up to one second.</returns>
    protected static TimeSpan GetRetryDelay(int consecutiveErrors)
    {
        if (consecutiveErrors <= 1)
        {
            return TimeSpan.Zero;
        }

        return TimeSpan.FromMilliseconds(Math.Min(1000, 25 * Math.Pow(2, Math.Min(consecutiveErrors, 10) - 2)));
    }

    /// <summary>
    /// Completes an asynchronous accept operation. Virtual so that tests can simulate accept failures.
    /// </summary>
    /// <param name="listener">The tcp listener.</param>
    /// <param name="result">The result of the accept operation.</param>
    /// <returns>The accepted socket.</returns>
    protected virtual Socket EndAcceptSocket(TcpListener listener, IAsyncResult result)
    {
        return listener.EndAcceptSocket(result);
    }

    /// <summary>
    /// Creates the decryptor for the specified reader.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The created decryptor.</returns>
    protected virtual IPipelinedDecryptor? CreateDecryptor(PipeReader reader)
    {
        return this._decryptorCreator?.Invoke(reader);
    }

    /// <summary>
    /// Creates the encryptor for the specified writer.
    /// </summary>
    /// <param name="writer">The writer.</param>
    /// <returns>The created encryptor.</returns>
    protected virtual IPipelinedEncryptor? CreateEncryptor(PipeWriter writer)
    {
        return this._encryptorCreator?.Invoke(writer);
    }

    private IConnection CreateConnection(Socket clientSocket, EndPoint? remoteEndPoint)
    {
        var socketConnection = SocketConnection.Create(clientSocket);
        return new Connection(socketConnection, this.CreateDecryptor(socketConnection.Input), this.CreateEncryptor(socketConnection.Output), this._loggerFactory.CreateLogger<Connection>(), remoteEndPoint);
    }

    private bool IsListening()
    {
        try
        {
            return this._clientListener?.Server.IsBound ?? false;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
    }

    private void LogAcceptError(Exception ex)
    {
        var now = Environment.TickCount64;
        var last = Interlocked.Read(ref this._lastAcceptErrorLogTicks);
        if (last != 0 && now - last < AcceptErrorLogIntervalMs)
        {
            Interlocked.Increment(ref this._suppressedAcceptErrors);
            return;
        }

        Interlocked.Exchange(ref this._lastAcceptErrorLogTicks, now == 0 ? 1 : now);
        var suppressed = Interlocked.Exchange(ref this._suppressedAcceptErrors, 0);
        this._logger.LogWarning(ex, "Error accepting the client socket on port {Port}; the listener keeps accepting ({Suppressed} similar errors not logged).", this._port, suppressed);
    }

    private async ValueTask ArmNextAcceptAfterErrorAsync()
    {
        var errors = Interlocked.Increment(ref this._consecutiveAcceptErrors);
        var delay = GetRetryDelay(errors);
        if (delay > TimeSpan.Zero)
        {
            await Task.Delay(delay).ConfigureAwait(false);
        }

        this.TryBeginAccept();
    }

    private void TryBeginAccept()
    {
        try
        {
            if (this._clientListener is { } listener && this.IsListening())
            {
                listener.BeginAcceptSocket(this.OnAccept, null);
            }
        }
        catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException)
        {
            // the listener was stopped in the meantime.
        }
        catch (Exception ex)
        {
            // Could not arm the accept (e.g. out of resources): try again after a pause, never give up silently.
            this.LogAcceptError(ex);
            _ = this.ArmNextAcceptAfterErrorAsync().AsTask();
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "VSTHRD100:Avoid async void methods", Justification = "Exceptions are catched.")]
    private async void OnAccept(IAsyncResult result)
    {
        try
        {
            Socket socket;
            try
            {
                if (this._clientListener is null)
                {
                    return;
                }

                socket = this.EndAcceptSocket(this._clientListener, result);
            }
            catch (ObjectDisposedException)
            {
                // this exception is expected when the clientListener got disposed. In this case we don't want to spam the log.
                return;
            }
            catch (SocketException ex) when (ex.SocketErrorCode == SocketError.OperationAborted)
            {
                this._logger.LogDebug(ex, "The listener was stopped.");
                return;
            }
            catch (Exception ex)
            {
                // e.g. a connection reset (10054) while accepting: this must not stop the port.
                this.LogAcceptError(ex);
                await this.ArmNextAcceptAfterErrorAsync().ConfigureAwait(false);
                return;
            }

            Interlocked.Exchange(ref this._consecutiveAcceptErrors, 0);

            // Accept the next client:
            this.TryBeginAccept();

            ClientAcceptingEventArgs? cancel = null;
            if (this.ClientAccepting is { } clientAccepting)
            {
                cancel = new ClientAcceptingEventArgs(socket);
                await clientAccepting.Invoke(cancel).ConfigureAwait(false);
            }

            if (cancel is null || !cancel.Cancel)
            {
                socket.NoDelay = true; // todo: option?

                // HNMO's web bridge tells the browser's address first (only trusted from this computer).
                var relayed = await ProxyHeader.TryReadAsync(socket).ConfigureAwait(false);
                var connection = this.CreateConnection(socket, relayed);

                if (this.ClientAccepted is { } clientAccepted)
                {
                    await clientAccepted.Invoke(new ClientAcceptedEventArgs(connection)).ConfigureAwait(false);
                }
            }
            else
            {
                socket.Dispose();
            }
        }
        catch (Exception ex)
        {
            this._logger.LogError(ex, "Unexpected error in OnAccept.");
        }
    }
}