// <copyright file="HostBlockHostedService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System.IO;
using System.Text.Json;
using System.Threading;
using HNMO.GameLogic;
using HNMO.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

/// <summary>
/// Wires <see cref="HostBlockCoordinator.Shared"/> into the host's server provider and containers,
/// evaluates any already-persisted signed policy on startup, polls for policy updates across processes,
/// and restarts containers if unblocked.
/// </summary>
internal sealed class HostBlockHostedService(IServiceProvider services, ILogger<HostBlockHostedService> logger) : IHostedService, IDisposable
{
    private CancellationTokenSource? _pollCts;
    private Task? _pollTask;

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
        var persistedStartedUtc = TryReadPersistedStartedUtc();
        HostBlockCoordinator.Shared.EvaluatePolicy(
            DeveloperHub.EvaluateFeaturePolicy(),
            immediateStopIfBlocked: persistedStartedUtc is null,
            persistedStartedUtc: persistedStartedUtc);

        this._pollCts = new CancellationTokenSource();
        var token = this._pollCts.Token;
        this._pollTask = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
            try
            {
                while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
                {
                    HostBlockCoordinator.Shared.EvaluatePolicy(
                        DeveloperHub.EvaluateFeaturePolicy(),
                        persistedStartedUtc: TryReadPersistedStartedUtc());
                }
            }
            catch (OperationCanceledException)
            {
            }
        }, CancellationToken.None);

        return Task.CompletedTask;
    }

    private static DateTimeOffset? TryReadPersistedStartedUtc()
    {
        try
        {
            var dir = Path.GetDirectoryName(DeveloperHub.StateFile);
            var fallbackDir = Path.GetDirectoryName(HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory)) ?? Path.Combine(AppContext.BaseDirectory, "save");
            var path = Path.Combine(string.IsNullOrWhiteSpace(dir) ? fallbackDir : dir, "host-block-state.json");
            if (!File.Exists(path))
            {
                return null;
            }

            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.TryGetProperty("StartedUtc", out var prop)
                && prop.ValueKind == JsonValueKind.String
                && DateTimeOffset.TryParse(prop.GetString(), out var parsed))
            {
                return parsed;
            }
        }
        catch
        {
        }

        return null;
    }

    /// <inheritdoc />
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (this._pollCts is not null)
        {
            await this._pollCts.CancelAsync().ConfigureAwait(false);
            if (this._pollTask is not null)
            {
                try
                {
                    await this._pollTask.ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        this._pollCts?.Dispose();
    }
}
