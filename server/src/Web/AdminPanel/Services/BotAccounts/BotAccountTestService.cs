// <copyright file="BotAccountTestService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services.BotAccounts;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Bots.TestRuns;
using HNMO.Interfaces;
using HNMO.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

/// <summary>
/// Starts and ends the test with real accounts. It takes the same turn as the other test runs with bots, so there is one
/// on this computer at a time. When the server starts, it removes the accounts which a crash left behind.
/// </summary>
/// <param name="configurationSource">The game settings of this server.</param>
/// <param name="persistence">The data of this season.</param>
/// <param name="services">The parts of the server which aren't there in every program with this panel.</param>
/// <param name="logger">The log of the server.</param>
public sealed class BotAccountTestService(
    IDataSource<GameConfiguration> configurationSource,
    IPersistenceContextProvider persistence,
    IServiceProvider services,
    ILogger<BotAccountTestService> logger) : BackgroundService
{
    /// <summary>The season number of the game version which the bots speak; every season has a port for it.</summary>
    private const byte ClientSeason = 106;

    private readonly Lock _lock = new();
    private CancellationTokenSource? _stop;
    private Task _running = Task.CompletedTask;

    /// <summary>Gets a value indicating whether this host may run test bots here.</summary>
    /// <remarks>In the Arena everybody plays with the characters of the Arena, so there is nothing to test.</remarks>
    public bool IsAvailable => this.IsGranted() && !HnmoSeasonInstance.IsArena && this.FindPort() is not null;

    /// <summary>Gets the test which goes on, or the last one.</summary>
    public BotAccountTest? Current { get; private set; }

    /// <summary>Gets whether this host may run test bots.</summary>
    internal Func<bool> IsGranted { get; init; } = static () => BotTestPermission.IsGranted();

    /// <summary>Gets what takes the turn on this computer; <c>null</c> as result while another season has it.</summary>
    internal Func<IDisposable?> TryTakeTurn { get; init; } = BotTestTurn.TryTake;

    /// <summary>Gets the file with the names of the accounts; <c>null</c> for the usual one.</summary>
    internal string? RegisterPath { get; init; }

    /// <summary>Gets how long to wait before the accounts of an earlier test are removed, and before the next try.</summary>
    internal TimeSpan CleanUpInterval { get; init; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Starts a test.
    /// </summary>
    /// <returns><c>false</c> when another run goes on, here or in another season, or this host may not.</returns>
    public async Task<bool> TryStartAsync()
    {
        if (!this.IsAvailable || this.FindPort() is not { } port)
        {
            return false;
        }

        var configuration = await this.GetConfigurationAsync().ConfigureAwait(false);
        lock (this._lock)
        {
            if (this.Current is { IsRunning: true } || this.TryTakeTurn() is not { } turn)
            {
                return false;
            }

            var test = new BotAccountTest(this.CreateStore(), configuration, port, logger);
            var stop = new CancellationTokenSource();
            this.Current = test;
            this._stop = stop;
            this._running = Task.Run(async () =>
            {
                using (turn)
                using (stop)
                {
                    await test.RunAsync(stop.Token).ConfigureAwait(false);
                }
            });
        }

        return true;
    }

    /// <summary>Ends the test early. The accounts are still removed.</summary>
    public void Stop()
    {
        lock (this._lock)
        {
            if (this.Current is { IsRunning: true })
            {
                try
                {
                    this._stop?.Cancel();
                }
                catch (ObjectDisposedException)
                {
                    // It has just ended by itself.
                }
            }
        }
    }

    /// <inheritdoc />
    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        this.Stop();
#pragma warning disable VSTHRD003 // It runs on the thread pool and waits for nobody.
        await Task.WhenAny(this._running, Task.Delay(TimeSpan.FromSeconds(10), CancellationToken.None)).ConfigureAwait(false);
#pragma warning restore VSTHRD003
        await base.StopAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (this.CreateStore().GetRegistered().Count > 0)
            {
                await Task.Delay(this.CleanUpInterval, stoppingToken).ConfigureAwait(false);
                using var turn = this.TryTakeTurn();
                if (turn is not null && await this.TryRemoveLeftoversAsync(stoppingToken).ConfigureAwait(false))
                {
                    return;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // The server ends.
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Couldn't read which accounts of an earlier test are still there.");
        }
    }

    private async Task<bool> TryRemoveLeftoversAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await this.CreateStore().RemoveAllAsync(await this.GetConfigurationAsync().ConfigureAwait(false), cancellationToken).ConfigureAwait(false) == 0;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Couldn't remove the accounts of an earlier test; trying again in a minute.");
            return false;
        }
    }

    private async ValueTask<GameConfiguration> GetConfigurationAsync()
        => await configurationSource.GetOwnerAsync(Guid.Empty).ConfigureAwait(false)
           ?? throw new InvalidOperationException("The game settings aren't loaded.");

    private int? FindPort()
        => services.GetService<IEnumerable<IConnectServer>>()?
            .FirstOrDefault(s => s.ServerState == ServerState.Started && s.Settings.Client.Season == ClientSeason)?
            .Settings.ClientListenerPort;

    private BotAccountStore CreateStore() => new(
        persistence,
        services.GetService<ISharedPersistenceContextProvider>(),
        services.GetService<ILoginServer>(),
        services.GetService<IFinalAccountDeletion>(),
        this.RegisterPath);
}
