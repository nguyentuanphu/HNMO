// <copyright file="ChatServerListener.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ChatServer;

using System.ComponentModel;
using System.IO.Pipelines;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.PlugIns;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging;

/// <summary>
/// A listener which listens to the specified endpoint and provides the initialized <see cref="IConnection"/> by the event <see cref="ClientAccepted"/>.
/// </summary>
public class ChatServerListener
{
    private readonly ChatServerEndpoint _endpoint;
    private readonly PlugInManager _plugInManager;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger<ChatServerListener> _logger;
    private readonly TimeSpan? _idleTimeout;
    private readonly PreAuthIpGate _preAuthIpGate;
    private readonly Func<string?>? _advertisedHostProvider;
    private Listener? _chatClientListener;
    private BridgeListenerHost? _bridgeListener;
    private IDisposable? _registration;
    private string? _primaryError;

    /// <summary>
    /// Initializes a new instance of the <see cref="ChatServerListener" /> class.
    /// </summary>
    /// <param name="endpoint">The endpoint.</param>
    /// <param name="plugInManager">The plug in manager.</param>
    /// <param name="loggerFactory">The logger factory.</param>
    /// <param name="idleTimeout">Optional idle timeout after which silent connections are closed.</param>
    /// <param name="preAuthGateOptions">Optional pre-auth gate configuration; <see langword="null"/> resolves from host settings and environment.</param>
    /// <param name="advertisedHostProvider">Optional callback returning the current advertised IP/host for endpoint snapshots.</param>
    public ChatServerListener(
        ChatServerEndpoint endpoint,
        PlugInManager plugInManager,
        ILoggerFactory loggerFactory,
        TimeSpan? idleTimeout = null,
        PreAuthGateOptions? preAuthGateOptions = null,
        Func<string?>? advertisedHostProvider = null)
    {
        this._endpoint = endpoint;
        this._plugInManager = plugInManager;
        this._loggerFactory = loggerFactory;
        this._logger = loggerFactory.CreateLogger<ChatServerListener>();
        this._idleTimeout = idleTimeout;
        this._preAuthIpGate = new PreAuthIpGate(preAuthGateOptions ?? ResolveDefaultPreAuthGateOptions());
        this._advertisedHostProvider = advertisedHostProvider;
    }

    /// <summary>
    /// Occurs when a new client was accepted.
    /// </summary>
    public event AsyncEventHandler<ClientAcceptedEventArgs>? ClientAccepted;

    /// <summary>
    /// Occurs when a client has been accepted by the tcp listener, but before a <see cref="Connection"/> is created.
    /// </summary>
    public event AsyncEventHandler<CancelEventArgs>? ClientAccepting;

    /// <summary>
    /// Gets a value indicating whether the primary TCP listener is currently bound.
    /// </summary>
    public bool IsPrimaryBound => this._chatClientListener?.IsBound ?? false;

    /// <summary>
    /// Gets the last primary bind error message, if binding failed.
    /// </summary>
    public string? PrimaryError => this._primaryError;

    /// <summary>
    /// Starts the tcp listener of this instance.
    /// </summary>
    public void Start()
    {
        var port = this._endpoint.NetworkPort;
        var variant = $"{this._endpoint.ClientVersion.Season}.{this._endpoint.ClientVersion.Episode} {this._endpoint.ClientVersion.Language}";
        this._primaryError = null;
        this._chatClientListener = new Listener(port, this.CreateDecryptor, _ => null, this._loggerFactory, this._idleTimeout);
        this._chatClientListener.ClientAccepted += this.OnListenerClientAcceptedAsync;
        this._chatClientListener.ClientAccepting += async args => await this.ClientAccepting.SafeInvokeAsync(args).ConfigureAwait(false);
        this._chatClientListener.ClientEndpointAccepting += this.OnClientEndpointAcceptingAsync;
        try
        {
            this._chatClientListener.Start();
        }
        catch (Exception ex)
        {
            var error = $"bind 0.0.0.0:{port} failed: {ex.Message}";
            this._primaryError = error;
            this._logger.LogError(ex, "ChatServer listener failed to bind port {Port}.", port);
            this._chatClientListener.Stop();
            this._bridgeListener?.Stop();
            this._bridgeListener = null;

            var failedBridgePort = ProxyHeader.BridgePortFor(port, ProxyHeader.BridgePortOffset);
            var failedBridgeState = ProxyHeader.BridgePortOffset == 0 ? EndpointBindState.Off : EndpointBindState.Stopped;
            this._registration?.Dispose();
            this._registration = EndpointRegistry.Register(() => new EndpointSnapshot(
                "ChatServer",
                null,
                variant,
                "0.0.0.0",
                port,
                EndpointBindState.Stopped,
                null,
                port,
                "127.0.0.1",
                failedBridgePort,
                failedBridgeState,
                error,
                0,
                null,
                error));
            throw;
        }

        // The web bridge's listener (see ProxyHeader): its connections carry the browser's address first. A failed bind
        // is tried again (BridgeListenerHost) and shows in the endpoint snapshot.
        this._bridgeListener?.Stop();
        var bridge = new BridgeListenerHost(
            port,
            bridgePort =>
            {
                var listener = new Listener(bridgePort, this.CreateDecryptor, _ => null, this._loggerFactory, bridge: true, idleTimeout: this._idleTimeout);
                listener.ClientAccepted += this.OnListenerClientAcceptedAsync;
                listener.ClientAccepting += async args => await this.ClientAccepting.SafeInvokeAsync(args).ConfigureAwait(false);
                listener.ClientEndpointAccepting += this.OnClientEndpointAcceptingAsync;
                return listener;
            },
            this._loggerFactory.CreateLogger<ChatServerListener>());
        bridge.Start();
        this._bridgeListener = bridge;

        var primary = this._chatClientListener;
        this._registration?.Dispose();
        this._registration = EndpointRegistry.Register(() => new EndpointSnapshot(
            "ChatServer",
            null,
            variant,
            "0.0.0.0",
            port,
            primary.IsBound ? EndpointBindState.Bound : EndpointBindState.Stopped,
            this._advertisedHostProvider?.Invoke(),
            port,
            "127.0.0.1",
            bridge.BridgePort,
            bridge.State,
            bridge.Error,
            bridge.Attempts,
            bridge.BoundUtc,
            this._primaryError));
    }

    /// <summary>
    /// Stops this instance.
    /// </summary>
    public void Stop()
    {
        this._chatClientListener?.Stop();
        this._bridgeListener?.Stop();
        this._bridgeListener = null;
        this._registration?.Dispose();
        this._registration = null;
    }

    private static PreAuthGateOptions ResolveDefaultPreAuthGateOptions()
    {
        var hostSettings = HostSettingsStore.TryLoad(HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory));
        var baseOptions = hostSettings is null
            ? new PreAuthGateOptions()
            : new PreAuthGateOptions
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
        return PreAuthGateOptions.ApplyEnvironmentOverrides(baseOptions);
    }

    private IPipelinedDecryptor? CreateDecryptor(PipeReader pipeReader)
    {
        var encryptionFactoryPlugIn = this._plugInManager.GetStrategy<ClientVersion, INetworkEncryptionFactoryPlugIn>(this._endpoint.ClientVersion)
                                      ?? this._plugInManager.GetStrategy<ClientVersion, INetworkEncryptionFactoryPlugIn>(default);
        return encryptionFactoryPlugIn?.CreateDecryptor(pipeReader, DataDirection.ClientToServer);
    }

    private ValueTask OnClientEndpointAcceptingAsync(ClientAcceptingEventArgs e)
    {
        this._preAuthIpGate.TryAdmit(e);
        return ValueTask.CompletedTask;
    }

    private async ValueTask OnListenerClientAcceptedAsync(ClientAcceptedEventArgs args)
    {
        if (args.AcceptedConnection is Connection rawConnection
            && !await this._preAuthIpGate.AttachConnectionAsync(rawConnection, this._logger).ConfigureAwait(false))
        {
            return;
        }

        await this.ClientAccepted.SafeInvokeAsync(args).ConfigureAwait(false);
    }
}