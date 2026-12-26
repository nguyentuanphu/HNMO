// <copyright file="BotTestRunService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.Bots.TestRuns;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;

/// <summary>
/// Starts and ends the test runs with bots of this server program. There is one at a time, and its report stays until the
/// next one or until the server ends; it isn't bound to a page of the panel.
/// </summary>
public sealed class BotTestRunService : IAsyncDisposable
{
    private readonly IDataSource<GameConfiguration> _configurationSource;
    private readonly Func<bool> _isGranted;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private BotTestRun? _current;

    /// <summary>
    /// Initializes a new instance of the <see cref="BotTestRunService"/> class.
    /// </summary>
    /// <param name="configurationSource">The game settings of this server.</param>
    public BotTestRunService(IDataSource<GameConfiguration> configurationSource)
        : this(configurationSource, static () => BotTestPermission.IsGranted())
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="BotTestRunService"/> class.
    /// </summary>
    /// <param name="configurationSource">The game settings of this server.</param>
    /// <param name="isGranted">Whether this host may run test bots.</param>
    internal BotTestRunService(IDataSource<GameConfiguration> configurationSource, Func<bool> isGranted)
    {
        this._configurationSource = configurationSource;
        this._isGranted = isGranted;
    }

    /// <summary>Gets a value indicating whether this host may run test bots.</summary>
    public bool IsAvailable => this._isGranted();

    /// <summary>Gets the run which goes on, or the last one.</summary>
    public BotTestRun? Current => Volatile.Read(ref this._current);

    /// <summary>
    /// Gets the game settings of this server.
    /// </summary>
    /// <returns>The game settings.</returns>
    public async ValueTask<GameConfiguration> GetConfigurationAsync()
        => await this._configurationSource.GetOwnerAsync(Guid.Empty).ConfigureAwait(false)
           ?? throw new InvalidOperationException("The game settings aren't loaded.");

    /// <summary>
    /// Starts a run with one bot.
    /// </summary>
    /// <param name="settings">What the host chose.</param>
    /// <param name="speed">How many times faster than normal.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>false</c> when another run goes on or this host may not.</returns>
    public async ValueTask<bool> TryStartAsync(BotTestSettings settings, int speed, CancellationToken cancellationToken = default)
    {
        if (!this.IsAvailable)
        {
            return false;
        }

        await this._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (this._current is { IsRunning: true })
            {
                return false;
            }

            var configuration = await this.GetConfigurationAsync().ConfigureAwait(false);
            var copy = await GameConfigurationCopy.CreateAsync(configuration, cancellationToken).ConfigureAwait(false);
            var world = BotTestWorld.Create(copy, new InMemoryPersistenceContextProvider(), speed);
            var run = await BotTestRun.StartAsync(world, settings, cancellationToken).ConfigureAwait(false);
            var previous = Interlocked.Exchange(ref this._current, run);
            if (previous is not null)
            {
                await previous.DisposeAsync().ConfigureAwait(false);
            }

            _ = this.EndWhenRevokedAsync(run);
            return true;
        }
        finally
        {
            this._gate.Release();
        }
    }

    /// <summary>
    /// Ends the run which goes on. Its report stays.
    /// </summary>
    /// <returns>The task.</returns>
    public async ValueTask StopAsync()
    {
        if (this.Current is { } run)
        {
            await run.StopAsync().ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref this._current, null) is { } run)
        {
            await run.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>The developer can switch the function off while a run goes on.</summary>
    private async Task EndWhenRevokedAsync(BotTestRun run)
    {
        while (run.IsRunning)
        {
            if (!this.IsAvailable)
            {
                await run.StopAsync().ConfigureAwait(false);
                return;
            }

            await Task.Delay(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }
    }
}
