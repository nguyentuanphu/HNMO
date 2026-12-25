// <copyright file="ChatServerListener.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ChatServer;

using System.IO.Pipelines;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.PlugIns;
using Microsoft.Extensions.Logging;

/// <summary>
/// Hosts the primary TCP listener, loopback web-bridge listener, pre-authentication IP gate, and endpoint registry entry for one <see cref="ChatServerEndpoint"/>.
/// </summary>
public class ChatServerListener : IDisposable
{
    private readonly ChatServerEndpoint _endpoint;
    private readonly PlugInManager? _plugInManager;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger<ChatServerListener> _logger;
    private readonly TimeSpan? _idleTimeout;
    private readonly PreAuthIpGate _preAuthGate;

    private Listener? _primaryListener;
    private BridgeListenerHost? _bridgeHost;
    private IDisposable? _endpointRegistration;

    /// <summary>
    /// Initializes a new instance of the <see cref="ChatServerListener"/> class.
    /// </summary>
    /// <param name="endpoint">The chat-server endpoint definition.</param>
    /// <param name="plugInManager">Optional plug-in manager used to resolve client-to-server decryption strategies.</param>
    /// <param name="loggerFactory">The logger factory.</param>
    /// <param name="idleTimeout">Optional socket idle timeout.</param>
    /// <param name="preAuthGateOptions">The limits for clients; the environment can change each of them.</param>
    public ChatServerListener(
        ChatServerEndpoint endpoint,
        PlugInManager? plugInManager,
        ILoggerFactory loggerFactory,
        TimeSpan? idleTimeout = null,
        PreAuthGateOptions? preAuthGateOptions = null)
        : this(endpoint, plugInManager, loggerFactory, idleTimeout, new PreAuthIpGate(PreAuthGateOptions.ApplyEnvironmentOverrides(preAuthGateOptions ?? new())))
    {
    }

    internal ChatServerListener(
        ChatServerEndpoint endpoint,
        PlugInManager? plugInManager,
        ILoggerFactory loggerFactory,
        TimeSpan? idleTimeout,
        PreAuthIpGate preAuthGate)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentNullException.ThrowIfNull(loggerFactory);

        this._endpoint = endpoint;
        this._plugInManager = plugInManager;
        this._loggerFactory = loggerFactory;
        this._logger = loggerFactory.CreateLogger<ChatServerListener>();
        this._idleTimeout = idleTimeout > TimeSpan.Zero ? idleTimeout : null;
        this._preAuthGate = preAuthGate;
    }

    /// <summary>
    /// Occurs before an incoming connection is accepted.
    /// </summary>
    public event EventHandler<ClientAcceptingEventArgs>? ClientAccepting;

    /// <summary>
    /// Occurs after an incoming connection has been accepted and passed pre-authentication admission.
    /// </summary>
    public event AsyncEventHandler<ClientAcceptedEventArgs>? ClientAccepted;

    /// <summary>
    /// Gets the bound local TCP port of the primary listener, or <c>0</c> when stopped.
    /// </summary>
    public int BoundPort => this._primaryListener?.BoundPort ?? 0;

    /// <summary>
    /// Resolves the network encryption strategy plug-in for <paramref name="version"/>, falling back to the default invariant strategy.
    /// </summary>
    /// <param name="plugInManager">The plug-in manager.</param>
    /// <param name="version">The endpoint client version.</param>
    /// <returns>The resolved strategy plug-in, or <see langword="null"/> when unavailable.</returns>
    public static INetworkEncryptionFactoryPlugIn? ResolveEncryptionStrategy(PlugInManager? plugInManager, ClientVersion version)
    {
        if (plugInManager is null)
        {
            return null;
        }

        return plugInManager.GetStrategy<ClientVersion, INetworkEncryptionFactoryPlugIn>(version)
               ?? plugInManager.GetStrategy<ClientVersion, INetworkEncryptionFactoryPlugIn>(default);
    }

    /// <summary>
    /// Starts the primary listener, loopback web-bridge listener, and endpoint snapshot registration.
    /// </summary>
    public void Start()
    {
        if (this._primaryListener is not null)
        {
            return;
        }

        var primary = this.BuildSocketListener(this._endpoint.NetworkPort, bridge: false);
        primary.Start();

        var effectivePrimaryPort = primary.BoundPort > 0 ? primary.BoundPort : this._endpoint.NetworkPort;
        var bridge = new BridgeListenerHost(
            effectivePrimaryPort,
            bridgePort => this.BuildSocketListener(bridgePort, bridge: true),
            this._logger);
        bridge.Start();

        var variantLabel = $"{this._endpoint.ClientVersion.Season}.{this._endpoint.ClientVersion.Episode} {this._endpoint.ClientVersion.Language}";
        this._primaryListener = primary;
        this._bridgeHost = bridge;
        this._endpointRegistration = EndpointRegistry.Register(() => new EndpointSnapshot(
            Role: "ChatServer",
            ServerId: null,
            ClientVariant: variantLabel,
            PrimaryBindAddress: "0.0.0.0",
            PrimaryPort: effectivePrimaryPort,
            PrimaryState: primary.IsBound ? EndpointBindState.Bound : EndpointBindState.Stopped,
            AdvertisedHost: null,
            AdvertisedPort: effectivePrimaryPort,
            BridgeBindAddress: "127.0.0.1",
            BridgePort: bridge.BridgePort,
            BridgeState: bridge.State,
            BridgeError: bridge.Error,
            BridgeAttempts: bridge.Attempts,
            BridgeBoundUtc: bridge.BoundUtc));
    }

    /// <summary>
    /// Stops both listeners and unregisters the endpoint snapshot.
    /// </summary>
    public void Stop()
    {
        Interlocked.Exchange(ref this._endpointRegistration, null)?.Dispose();
        Interlocked.Exchange(ref this._bridgeHost, null)?.Dispose();
        Interlocked.Exchange(ref this._primaryListener, null)?.Stop();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        this.Stop();
    }

    private DecryptingListener BuildSocketListener(int port, bool bridge)
    {
        var listener = new DecryptingListener(this, port, bridge);
        listener.ClientAccepting += this.OnRawAccepting;
        listener.ClientEndpointAccepting += this.OnEndpointAccepting;
        listener.ClientAccepted += this.OnAccepted;
        return listener;
    }

    private void OnRawAccepting(object? sender, ClientAcceptingEventArgs e) => this.ClientAccepting?.Invoke(this, e);

    private void OnEndpointAccepting(object? sender, ClientAcceptingEventArgs e)
    {
        if (!this._preAuthGate.TryAdmit(e.RemoteEndPoint, out var lease))
        {
            e.Cancel = true;
            return;
        }

        if (lease is not null)
        {
            e.RegisterCleanup(lease.Dispose);
        }

        this.ClientAccepting?.Invoke(this, e);
    }

    private void OnAccepted(object? sender, ClientAcceptedEventArgs e) => _ = this.TakeInAsync(e);

    private async Task TakeInAsync(ClientAcceptedEventArgs e)
    {
        try
        {
            var connection = e.AcceptedConnection;
            await this._preAuthGate.AttachConnectionAsync(connection).ConfigureAwait(false);
            if (this._preAuthGate.IsBlocked(connection.EndPoint))
            {
                await connection.DisconnectAsync().ConfigureAwait(false);
                return;
            }

            await this.ClientAccepted.SafeInvokeAsync(e).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // The next client must be able to connect.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            this._logger.LogError(exception, "A chat client couldn't be taken in.");
            await e.AcceptedConnection.DisconnectAsync().ConfigureAwait(false);
        }
    }

    private sealed class DecryptingListener(ChatServerListener owner, int port, bool bridge)
        : Listener(port, owner._loggerFactory, bridge, owner._idleTimeout)
    {
        protected override IPipelinedDecryptor? CreateDecryptor(PipeReader source)
            => ResolveEncryptionStrategy(owner._plugInManager, owner._endpoint.ClientVersion)?.CreateDecryptor(source, DataDirection.ClientToServer);
    }
}
