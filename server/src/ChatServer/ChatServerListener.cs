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
    private Listener? _chatClientListener;
    private BridgeListenerHost? _bridgeListener;
    private IDisposable? _registration;

    /// <summary>
    /// Initializes a new instance of the <see cref="ChatServerListener" /> class.
    /// </summary>
    /// <param name="endpoint">The endpoint.</param>
    /// <param name="plugInManager">The plug in manager.</param>
    /// <param name="loggerFactory">The logger factory.</param>
    /// <param name="idleTimeout">Optional idle timeout after which silent connections are closed.</param>
    /// <param name="preAuthGateOptions">Optional pre-auth gate configuration; <see langword="null"/> resolves from host settings and environment.</param>
    public ChatServerListener(ChatServerEndpoint endpoint, PlugInManager plugInManager, ILoggerFactory loggerFactory, TimeSpan? idleTimeout = null, PreAuthGateOptions? preAuthGateOptions = null)
    {
        this._endpoint = endpoint;
        this._plugInManager = plugInManager;
        this._loggerFactory = loggerFactory;
        this._logger = loggerFactory.CreateLogger<ChatServerListener>();
        this._idleTimeout = idleTimeout;
        this._preAuthIpGate = new PreAuthIpGate(preAuthGateOptions ?? ResolveDefaultPreAuthGateOptions());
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
    /// Starts the tcp listener of this instance.
    /// </summary>
    public void Start()
    {
        this._chatClientListener = new Listener(this._endpoint.NetworkPort, this.CreateDecryptor, _ => null, this._loggerFactory, this._idleTimeout);
        this._chatClientListener.ClientAccepted += this.OnListenerClientAcceptedAsync;
        this._chatClientListener.ClientAccepting += async args => await this.ClientAccepting.SafeInvokeAsync(args).ConfigureAwait(false);
        this._chatClientListener.ClientEndpointAccepting += this.OnClientEndpointAcceptingAsync;
        this._chatClientListener.Start();

        // The web bridge's listener (see ProxyHeader): its connections carry the browser's address first. A failed bind
        // is tried again (BridgeListenerHost) and shows in the endpoint snapshot.
        this._bridgeListener?.Stop();
        var bridge = new BridgeListenerHost(
            this._endpoint.NetworkPort,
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
        var port = this._endpoint.NetworkPort;
        var variant = $"{this._endpoint.ClientVersion.Season}.{this._endpoint.ClientVersion.Episode} {this._endpoint.ClientVersion.Language}";
        this._registration?.Dispose();
        this._registration = EndpointRegistry.Register(() => new EndpointSnapshot(
            "ChatServer",
            null,
            variant,
            "0.0.0.0",
            port,
            primary.IsBound ? EndpointBindState.Bound : EndpointBindState.Stopped,
            null,
            port,
            "127.0.0.1",
            bridge.BridgePort,
            bridge.State,
            bridge.Error,
            bridge.Attempts,
            bridge.BoundUtc));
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
        if (!this._preAuthIpGate.TryAcquire(e.RemoteEndPoint, out var lease))
        {
            e.Cancel = true;
            return ValueTask.CompletedTask;
        }

        if (lease is not null)
        {
            e.RegisterCleanup(lease.Dispose);
        }

        return ValueTask.CompletedTask;
    }

    private async ValueTask OnListenerClientAcceptedAsync(ClientAcceptedEventArgs args)
    {
        if (args.AcceptedConnection is Connection rawConnection)
        {
            if (this._preAuthIpGate.IsConnectionBlocked(rawConnection))
            {
                await rawConnection.DisconnectAsync().ConfigureAwait(false);
                return;
            }

            rawConnection.MalformedPacketReceived += ex =>
            {
                if (this._preAuthIpGate.RecordMalformedPacket(rawConnection, rawConnection.EndPoint))
                {
                    this._logger.LogWarning(
                        ex,
                        "Chat pre-auth gate blocked {RemoteEndPoint} after exceeding malformed packet strikes.",
                        rawConnection.EndPoint);
                    _ = Task.Run(() => rawConnection.DisconnectAsync().AsTask());
                }
            };
            rawConnection.ShouldAcceptPacket = () =>
            {
                if (this._preAuthIpGate.IsConnectionBlocked(rawConnection))
                {
                    return false;
                }

                if (!this._preAuthIpGate.IsExempt(rawConnection.EndPoint)
                    && !this._preAuthIpGate.TryConsumeConnectionRate(rawConnection))
                {
                    this._logger.LogWarning(
                        "Chat pre-auth gate disconnected {RemoteEndPoint} after exceeding packet rate.",
                        rawConnection.EndPoint);
                    return false;
                }

                return true;
            };
        }

        await this.ClientAccepted.SafeInvokeAsync(args).ConfigureAwait(false);
    }
}