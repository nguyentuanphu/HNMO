// <copyright file="ChatServerContainer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.Initialization;
using Microsoft.Extensions.Logging;

/// <summary>
/// A container which takes care of the <see cref="Interfaces.IChatServer"/>.
/// It initializes and restarts it, as soon as the database is reinitialized.
/// </summary>
public class ChatServerContainer : ServerContainerBase
{
    private readonly ChatServer.ChatServer _chatServer;
    private readonly IPersistenceContextProvider _persistenceContextProvider;
    private readonly ILogger<ChatServerContainer> _logger;
    private readonly IList<IManageableServer>? _servers;

    /// <summary>Gets or sets a test override for whether chat server starts for the current season.</summary>
    internal Func<bool>? ShouldStartGameServersOverride { get; set; }

    /// <summary>
    /// Initializes a new instance of the <see cref="ChatServerContainer"/> class.
    /// </summary>
    /// <param name="chatServer">The chat server.</param>
    /// <param name="persistenceContextProvider">The persistence context provider.</param>
    /// <param name="setupService">The setup service.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="servers">Optional server list so the chat server is included in shutdown and auto-start sweeps.</param>
    public ChatServerContainer(
        ChatServer.ChatServer chatServer,
        IPersistenceContextProvider persistenceContextProvider,
        SetupService setupService,
        ILogger<ChatServerContainer> logger,
        IList<IManageableServer>? servers = null)
        : base(setupService, logger)
    {
        this._chatServer = chatServer;
        this._persistenceContextProvider = persistenceContextProvider;
        this._logger = logger;
        this._servers = servers;
    }

    /// <inheritdoc />
    protected override async Task StartInnerAsync(CancellationToken cancellationToken)
    {
        if (HNMO.GameLogic.HostBlockCoordinator.Shared.IsStartRefused)
        {
            this._logger.LogWarning("Hub host block is active; keeping chat server closed.");
            return;
        }

        if (!this.ShouldStartForCurrentSeason())
        {
            this._logger.LogInformation("Season 6.3 is turned off (background AdminPanel and services mode); keeping S6.3 chat server closed.");
            return;
        }

        using var persistenceContext = this._persistenceContextProvider.CreateNewConfigurationContext();
        var definitions = await persistenceContext.GetAsync<ChatServerDefinition>(cancellationToken).ConfigureAwait(false);
        if (definitions.FirstOrDefault() is { } definition)
        {
            var runtimePortOffset = Program.RuntimePortsShiftedInMemory ? 0 : DeveloperFolderPortPlanner.ResolveRuntimePortOffset();
            this._chatServer.Initialize(definition.ConvertToSettings(runtimePortOffset));
            if (this._servers is not null && !this._servers.Contains(this._chatServer))
            {
                this._servers.Add(this._chatServer);
            }

            await this._chatServer.StartAsync(cancellationToken).ConfigureAwait(false);
            if (this._chatServer.ServerState != ServerState.Started)
            {
                this._logger.LogError("ChatServer failed to enter Started state during startup (current state: {State}).", this._chatServer.ServerState);
            }
        }
        else
        {
            this._logger.LogWarning("No chat server configuration found.");
        }
    }

    /// <inheritdoc />
    protected override async Task StopInnerAsync(CancellationToken cancellationToken)
    {
        await this._chatServer.StopAsync(cancellationToken).ConfigureAwait(false);
        this._servers?.Remove(this._chatServer);
    }

    /// <inheritdoc />
    protected override async Task StartListenersAsync(CancellationToken cancellationToken)
    {
        if (HNMO.GameLogic.HostBlockCoordinator.Shared.IsStartRefused || !this.ShouldStartForCurrentSeason())
        {
            return;
        }

        if (!this._chatServer.IsInitialized)
        {
            this._logger.LogWarning("Skipping ChatServer listener start because ChatServer has not been initialized.");
            return;
        }

        // listeners are always started...
        await this._chatServer.StartAsync(cancellationToken).ConfigureAwait(false);
        if (this._chatServer.ServerState != ServerState.Started)
        {
            this._logger.LogError("ChatServer failed to enter Started state when starting listeners (current state: {State}).", this._chatServer.ServerState);
        }
    }

    private bool ShouldStartForCurrentSeason() =>
        this.ShouldStartGameServersOverride?.Invoke() ?? Program.ShouldStartGameServersForCurrentSeason();
}