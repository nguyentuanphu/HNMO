// <copyright file="HostBlockHostedService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System.Threading;
using HNMO.GameLogic;
using HNMO.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

/// <summary>
/// Wires <see cref="HostBlockCoordinator.Shared"/> into the host's server provider and containers,
/// evaluates any already-persisted signed policy on startup, and restarts containers if unblocked.
/// </summary>
internal sealed class HostBlockHostedService(IServiceProvider services, ILogger<HostBlockHostedService> logger) : IHostedService
{
    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        HostBlockCoordinator.Shared.Configure(
            getServers: () => services.GetRequiredService<IServerProvider>().Servers.ToList(),
            onUnblockedRestartAsync: async _ =>
            {
                if (services.GetService<ConnectServerContainer>() is { } connect)
                {
                    await connect.RestartAllAsync(onDatabaseInit: false).ConfigureAwait(false);
                }

                if (services.GetService<GameServerContainer>() is { } game)
                {
                    await game.RestartAllAsync(onDatabaseInit: false).ConfigureAwait(false);
                }

                if (services.GetService<ChatServerContainer>() is { } chat)
                {
                    await chat.RestartAllAsync(onDatabaseInit: false).ConfigureAwait(false);
                }
            },
            logger: logger);
        HostBlockCoordinator.Shared.EnsureSubscribed();
        HostBlockCoordinator.Shared.EvaluatePolicy(DeveloperHub.EvaluateFeaturePolicy(), immediateStopIfBlocked: true);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
