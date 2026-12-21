// <copyright file="ChatServerListener.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ChatServer;

using System.IO.Pipelines;
using System.Threading;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.PlugIns;
using HNMO.PlugIns;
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
    public ChatServerListener(
        ChatServerEndpoint endpoint,
        PlugInManager? plugInManager,
        ILoggerFactory loggerFactory,
        TimeSpan? idleTimeout = null)
        : this(endpoint, plugInManager, loggerFactory, idleTimeout, preAuthGate: null)
    {
    }

    internal ChatServerListener(
        ChatServerEndpoint endpoint,
        PlugInManager? plugInManager,
        ILoggerFactory loggerFactory,
        TimeSpan? idleTimeout,
        PreAuthIpGate? preAuthGate)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentNullException.ThrowIfNull(loggerFactory);

        this._endpoint = endpoint;
        this._plugInManager = plugInManager;
        this._loggerFactory = loggerFactory;
        this._logger = loggerFactory.CreateLogger<ChatServerListener>();
        this._idleTimeout = idleTimeout > TimeSpan.Zero ? idleTimeout : null;
        this._preAuthGate = preAuthGate ?? CreateConfiguredPreAuthGate();
    }

    /// <summary>
    /// Occurs before an incoming connection is accepted.
    /// </summary>
    public event AsyncEventHandler<ClientAcceptingEventArgs>? ClientAccepting;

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

    private static PreAuthIpGate CreateConfiguredPreAuthGate()
    {
        var baseOpts = new PreAuthGateOptions();
        var hostSettings = HostSettingsStore.TryLoad(HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory));
        if (hostSettings is not null)
        {
            baseOpts = baseOpts with
            {
                MaxConcurrentPerIp = Math.Max(1, hostSettings.PreAuthMaxConcurrentPerIp),
                BurstPerIp = Math.Max(1, hostSettings.PreAuthBurstPerIp),
                ReplenishPerSecond = hostSettings.PreAuthReplenishPerSecond > 0 ? hostSettings.PreAuthReplenishPerSecond : PreAuthIpGate.DefaultReplenishPerSecond,
                MalformedStrikeThreshold = Math.Max(1, hostSettings.PreAuthMalformedStrikeThreshold),
                MalformedIpStrikeThreshold = Math.Max(1, hostSettings.PreAuthMalformedIpStrikeThreshold),
                BanDuration = hostSettings.PreAuthBanSeconds > 0 ? TimeSpan.FromSeconds(hostSettings.PreAuthBanSeconds) : PreAuthIpGate.DefaultBanDuration,
                ConnectionRateBurst = Math.Max(1, hostSettings.PreAuthConnectionRateBurst),
                ConnectionRateReplenishPerSecond = hostSettings.PreAuthConnectionRateReplenishPerSecond > 0 ? hostSettings.PreAuthConnectionRateReplenishPerSecond : PreAuthIpGate.DefaultConnectionRateReplenishPerSecond,
                ExemptLoopback = hostSettings.PreAuthExemptLoopback,
                ExemptIps = hostSettings.PreAuthExemptIps ?? [],
            };
        }

        return new PreAuthIpGate(PreAuthGateOptions.ApplyEnvironmentOverrides(baseOpts));
    }

    private Listener BuildSocketListener(int port, bool bridge)
    {
        var listener = new Listener(
            port,
            this.CreateInboundDecryptor,
            encryptorCreator: null,
            this._loggerFactory,
            bridge,
            this._idleTimeout);

        listener.ClientAccepting += this.ForwardRawAcceptingAsync;
        listener.ClientEndpointAccepting += this.OnEndpointAcceptingAsync;
        listener.ClientAccepted += this.OnAcceptedAsync;
        return listener;
    }

    private IPipelinedDecryptor? CreateInboundDecryptor(PipeReader source)
    {
        var strategy = ResolveEncryptionStrategy(this._plugInManager, this._endpoint.ClientVersion);
        return strategy?.CreateDecryptor(source, DataDirection.ClientToServer);
    }

    private async ValueTask ForwardRawAcceptingAsync(ClientAcceptingEventArgs e)
    {
        if (this.ClientAccepting is { } handler)
        {
            await handler.SafeInvokeAsync(e).ConfigureAwait(false);
        }
    }

    private async ValueTask OnEndpointAcceptingAsync(ClientAcceptingEventArgs e)
    {
        if (!this._preAuthGate.TryAdmit(e))
        {
            return;
        }

        if (this.ClientAccepting is { } handler)
        {
            await handler.SafeInvokeAsync(e).ConfigureAwait(false);
        }
    }

    private async ValueTask OnAcceptedAsync(ClientAcceptedEventArgs e)
    {
        if (e.AcceptedConnection is Connection concreteConnection)
        {
            if (!await this._preAuthGate.AttachConnectionAsync(concreteConnection, this._logger).ConfigureAwait(false))
            {
                return;
            }
        }
        else if (this._preAuthGate.IsBlocked(e.AcceptedConnection, e.AcceptedConnection.EndPoint))
        {
            await e.AcceptedConnection.DisconnectAsync().ConfigureAwait(false);
            return;
        }

        if (this.ClientAccepted is { } handler)
        {
            await handler.SafeInvokeAsync(e).ConfigureAwait(false);
        }
    }
}
