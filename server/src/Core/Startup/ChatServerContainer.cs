// <copyright file="ChatServerContainer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System.Threading;
using HNMO.ChatServer;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;

/// <summary>The chat server of this program. It gets its settings with the start of the program, but starts later.</summary>
/// <param name="servers">All servers of the program.</param>
/// <param name="chatServer">The chat server.</param>
/// <param name="initialize">Gives the chat server its settings.</param>
/// <param name="persistenceContextProvider">Gives the settings.</param>
/// <param name="hostSettings">What the host decides.</param>
/// <param name="logger">The logger.</param>
public sealed class ChatServerContainer(
    ServerList servers,
    IChatServer chatServer,
    Action<ChatServerSettings> initialize,
    IPersistenceContextProvider persistenceContextProvider,
    IServerHostSettings hostSettings,
    ILogger<ChatServerContainer> logger)
    : ServerContainerBase(logger)
{
    private bool _isInitialized;
    private bool _isAdded;

    /// <inheritdoc />
    public override async Task StartServersAsync(CancellationToken cancellationToken)
    {
        if (!this._isInitialized || !hostSettings.ShouldStartGameServers)
        {
            return;
        }

        try
        {
            await chatServer.StartAsync().ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // The host and the other servers stay up when the chat server can't start.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            this.Logger.LogError(exception, "The chat server {Server} couldn't be started.", chatServer.Description);
            return;
        }

        if (chatServer.ServerState != ServerState.Started)
        {
            this.Logger.LogError("The chat server {Server} doesn't run; it is {State}.", chatServer.Description, chatServer.ServerState);
        }
    }

    /// <inheritdoc />
    protected override async Task StartInnerAsync(CancellationToken cancellationToken)
    {
        ChatServerDefinition? definition = null;
        try
        {
            using var context = persistenceContextProvider.CreateNewConfigurationContext();
            var definitions = await context.GetAsync<ChatServerDefinition>(cancellationToken).ConfigureAwait(false);
            if (definitions.FirstOrDefault() is not { } first)
            {
                this.Logger.LogWarning("There are no settings of a chat server.");
                return;
            }

            definition = first;
            var settings = definition.ConvertToSettings();
            settings.PreAuthGate = hostSettings.PreAuthGate;
            initialize(settings);
            this._isInitialized = true;
            servers.Add(chatServer);
            this._isAdded = true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // The host and panel must still start when configuring the chat server fails.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            this._isInitialized = false;
            if (definition is not null)
            {
                servers.Add(chatServer);
                this._isAdded = true;
                this.Logger.LogError(exception, "The chat server {Server} couldn't be made.", definition.Description);
            }
            else
            {
                this.Logger.LogError(exception, "The chat server couldn't be loaded.");
            }
        }
    }

    /// <inheritdoc />
    protected override async Task StopInnerAsync(CancellationToken cancellationToken)
    {
        if (this._isInitialized)
        {
            this._isInitialized = false;
            this._isAdded = false;
            await this.ShutdownAsync(chatServer).ConfigureAwait(false);
            servers.Remove(chatServer);
        }
        else if (this._isAdded)
        {
            this._isAdded = false;
            servers.Remove(chatServer);
        }
    }
}
