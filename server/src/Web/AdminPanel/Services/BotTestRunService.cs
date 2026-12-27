// <copyright file="BotTestRunService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.Bots.TestRuns;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Starts and ends the test runs with bots of this server program. There is one at a time, and its report stays until the
/// next one or until the server ends; it isn't bound to a page of the panel.
/// </summary>
/// <remarks>
/// The other seasons are programs of their own on the same computer. One run at a time holds for all of them together (see
/// <see cref="BotTestTurn"/>), so a big run started in every season goes one season after the other.
/// </remarks>
public sealed class BotTestRunService : IAsyncDisposable
{
    private readonly IDataSource<GameConfiguration> _configurationSource;
    private readonly Func<bool> _isGranted;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Func<IDisposable?> _tryTakeTurn;
    private readonly Func<BotTestRun, DateTime, Task<bool>> _sendReport;
    private readonly ILogger _logger = NullLogger.Instance;
    private BotTestRun? _current;
    private BotTestPlan? _plan;

    /// <summary>
    /// Initializes a new instance of the <see cref="BotTestRunService"/> class.
    /// </summary>
    /// <param name="configurationSource">The game settings of this server.</param>
    /// <param name="logger">The log of the server.</param>
    public BotTestRunService(IDataSource<GameConfiguration> configurationSource, ILogger<BotTestRunService> logger)
        : this(configurationSource, static () => BotTestPermission.IsGranted())
    {
        this._logger = logger;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="BotTestRunService"/> class.
    /// </summary>
    /// <param name="configurationSource">The game settings of this server.</param>
    /// <param name="isGranted">Whether this host may run test bots.</param>
    /// <param name="tryTakeTurn">Takes the turn on this computer; <c>null</c> as result while another season has it.</param>
    /// <param name="sendReport">Sends the finished run report to the developer hub.</param>
    internal BotTestRunService(
        IDataSource<GameConfiguration> configurationSource,
        Func<bool> isGranted,
        Func<IDisposable?>? tryTakeTurn = null,
        Func<BotTestRun, DateTime, Task<bool>>? sendReport = null)
    {
        this._tryTakeTurn = tryTakeTurn ?? BotTestTurn.TryTake;
        this._configurationSource = configurationSource;
        this._isGranted = isGranted;
        this._sendReport = sendReport ?? ((run, endedAtUtc) => DeveloperHub.SendTestBotRunAsync(run, endedAtUtc, isGranted: this._isGranted));
    }

    /// <summary>Gets a value indicating whether this host may run test bots.</summary>
    public bool IsAvailable => this._isGranted();

    /// <summary>Gets the run which goes on, or the last one.</summary>
    public BotTestRun? Current => Volatile.Read(ref this._current);

    /// <summary>Gets the run which waits for its time or for its turn.</summary>
    public BotTestPlan? Plan => Volatile.Read(ref this._plan);

    /// <summary>Gets or sets how often a waiting run looks whether it can start.</summary>
    internal static TimeSpan WaitInterval { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Gets the game settings of this server.
    /// </summary>
    /// <returns>The game settings.</returns>
    public async ValueTask<GameConfiguration> GetConfigurationAsync()
        => await this._configurationSource.GetOwnerAsync(Guid.Empty).ConfigureAwait(false)
           ?? throw new InvalidOperationException("The game settings aren't loaded.");

    /// <summary>
    /// Starts a run now.
    /// </summary>
    /// <param name="settings">What the host chose.</param>
    /// <param name="speed">How many times faster than normal.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>false</c> when another run goes on, here or in another season, or this host may not.</returns>
    public async ValueTask<bool> TryStartAsync(BotTestSettings settings, int speed, CancellationToken cancellationToken = default)
    {
        if (!this.IsAvailable)
        {
            return false;
        }

        await this._gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (this._current is { IsRunning: true } || this._tryTakeTurn() is not { } turn)
            {
                return false;
            }

            try
            {
                var configuration = await this.GetConfigurationAsync().ConfigureAwait(false);
                var copy = await GameConfigurationCopy.CreateAsync(configuration, cancellationToken).ConfigureAwait(false);
                var world = BotTestWorld.Create(copy, new InMemoryPersistenceContextProvider(), speed);
                var run = await BotTestRun.StartAsync(world, settings, cancellationToken).ConfigureAwait(false);
                var previous = Interlocked.Exchange(ref this._current, run);
                if (previous is not null)
                {
                    await previous.DisposeAsync().ConfigureAwait(false);
                }

                _ = this.FollowAsync(run, turn);
                return true;
            }
            catch
            {
                turn.Dispose();
                throw;
            }
        }
        finally
        {
            this._gate.Release();
        }
    }

    /// <summary>
    /// Plans a run: it starts by itself at its time, as soon as no other season has one. The plan is kept until the server ends.
    /// </summary>
    /// <param name="settings">What the host chose.</param>
    /// <param name="speed">How many times faster than normal.</param>
    /// <param name="startsAtUtc">When it starts at the earliest.</param>
    /// <returns><c>false</c> when a run goes on or is planned here already, or this host may not.</returns>
    public bool TryPlan(BotTestSettings settings, int speed, DateTime startsAtUtc)
    {
        if (!this.IsAvailable || this._current is { IsRunning: true })
        {
            return false;
        }

        var plan = new BotTestPlan(settings, speed, startsAtUtc);
        if (Interlocked.CompareExchange(ref this._plan, plan, null) is { } known && (!known.IsOver || Interlocked.CompareExchange(ref this._plan, plan, known) != known))
        {
            return false;
        }

        _ = Task.Run(() => this.WaitAndStartAsync(plan));
        return true;
    }

    /// <summary>
    /// Ends the run which goes on, or takes back the planned one. The report stays.
    /// </summary>
    /// <returns>The task.</returns>
    public async ValueTask StopAsync()
    {
        this.Plan?.Cancel();
        if (this.Current is { } run)
        {
            await run.StopAsync().ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        this.Plan?.Cancel();
        if (Interlocked.Exchange(ref this._current, null) is { } run)
        {
            await run.DisposeAsync().ConfigureAwait(false);
        }
    }

    private async Task WaitAndStartAsync(BotTestPlan plan)
    {
        try
        {
            while (!plan.IsOver && this.IsAvailable)
            {
                plan.IsWaitingForTurn = DateTime.UtcNow >= plan.StartsAtUtc;
                if (plan.IsWaitingForTurn && await this.TryStartAsync(plan.Settings, plan.Speed, plan.CancellationToken).ConfigureAwait(false))
                {
                    return;
                }

                await Task.Delay(WaitInterval, plan.CancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // The host took it back.
        }
        catch (Exception ex)
        {
            this._logger.LogError(ex, "The planned test run couldn't start.");
            plan.Failure = ex;
        }
        finally
        {
            plan.End();
        }
    }

    /// <summary>Gives the turn on when the run ended. The developer can switch the function off while a run goes on.</summary>
    private async Task FollowAsync(BotTestRun run, IDisposable turn)
    {
        using var ownTurn = turn;
        while (run.IsRunning)
        {
            if (!this.IsAvailable)
            {
                await run.StopAsync().ConfigureAwait(false);
                return;
            }

            await Task.Delay(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
        }

        if (!this.IsAvailable)
        {
            return;
        }

        try
        {
            await this._sendReport(run, DateTime.UtcNow).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            this._logger.LogWarning(ex, "Could not send the finished test-bot run report.");
        }
    }
}
