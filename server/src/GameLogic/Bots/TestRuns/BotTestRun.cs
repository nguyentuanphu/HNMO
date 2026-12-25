// <copyright file="BotTestRun.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots.TestRuns;

using System.Diagnostics;
using System.Threading;
using HNMO.GameLogic.Attributes;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;

/// <summary>
/// A quick test run: one bot plays in its own world (see <see cref="BotTestWorld"/>), and what it reached and what went wrong
/// is written down.
/// </summary>
public sealed class BotTestRun : IAsyncDisposable
{
    private readonly BotTestProblemLog _problems;
    private readonly BotTestKillCounter _kills;
    private readonly BotTestSettings _settings;
    private readonly BotManager _bots = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly List<BotTestSample> _samples = [];
    private readonly HashSet<Guid> _firstItems = [];
    private readonly Lock _sync = new();
    private readonly long _start = Stopwatch.GetTimestamp();

    /// <summary>The world with its copy of all settings is big, so an ended run lets go of it and keeps only its report.</summary>
    private BotTestWorld? _world;
    private string _loginName = string.Empty;
    private BotPlayer? _bot;
    private BotTestSample? _latest;
    private Task? _work;
    private long _experience;
    private long _lastExperience;
    private int _deaths;
    private int _disposed;
    private BotTestLoadGuard? _load;

    private BotTestRun(BotTestWorld world, BotTestSettings settings)
    {
        this._world = world;
        this._problems = world.Problems;
        this._kills = world.Kills;
        this.Speed = world.Speed;
        this._settings = settings;
    }

    /// <summary>Gets or sets how often the bot is looked at.</summary>
    internal static TimeSpan LookInterval { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>Gets or sets a value indicating whether a busy computer ends a run. Off in tests, whose computer is always busy.</summary>
    internal static bool EndsOnLoad { get; set; } = true;

    /// <summary>Gets when the run started.</summary>
    public DateTime StartedAtUtc { get; } = DateTime.UtcNow;

    /// <summary>Gets what the host chose.</summary>
    public BotTestSettings Settings => this._settings;

    /// <summary>Gets how many times faster than normal it runs.</summary>
    public int Speed { get; }

    /// <summary>Gets the name of the bot.</summary>
    public string CharacterName { get; private set; } = string.Empty;

    /// <summary>Gets a value indicating whether the bot still plays.</summary>
    public bool IsRunning => this._work is { IsCompleted: false };

    /// <summary>Gets why the run ended.</summary>
    public BotTestEnd End { get; private set; }

    /// <summary>Gets the highest part of the whole processor (0 to 1) which the run needed.</summary>
    public double HighestShare => this._load?.HighestShare ?? 0;

    /// <summary>Gets how late the server was at worst while the run went on.</summary>
    public TimeSpan LongestDelay => this._load?.LongestDelay ?? TimeSpan.Zero;

    /// <summary>Gets how long it ran so far.</summary>
    public TimeSpan Elapsed { get; private set; }

    /// <summary>Gets what went wrong so far.</summary>
    public IReadOnlyList<BotTestProblem> Problems => this._problems.Problems;

    /// <summary>Gets how many further kinds of problems didn't fit into the list.</summary>
    public int DroppedProblems => this._problems.Dropped;

    /// <summary>Gets how far the bot got, once a tenth of the run.</summary>
    public IReadOnlyList<BotTestSample> Samples
    {
        get
        {
            lock (this._sync)
            {
                return [.. this._samples];
            }
        }
    }

    /// <summary>Gets how far the bot is now, or was at the end.</summary>
    public BotTestSample? Latest => Volatile.Read(ref this._latest);

    /// <summary>
    /// Starts a run.
    /// </summary>
    /// <param name="world">The world, which belongs to this run from now on.</param>
    /// <param name="settings">What the host chose.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The run.</returns>
    public static async ValueTask<BotTestRun> StartAsync(BotTestWorld world, BotTestSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(settings);
        using var visit = world.Scope.Enter();
        settings = settings with
        {
            Level = Math.Clamp(settings.Level, 1, world.Configuration.MaximumLevel),
            Duration = settings.Duration < BotTestSettings.MinimumDuration ? BotTestSettings.MinimumDuration
                : settings.Duration > BotTestSettings.MaximumDuration ? BotTestSettings.MaximumDuration
                : settings.Duration,
        };
        var run = new BotTestRun(world, settings);
        try
        {
            var before = Environment.CpuUsage.TotalTime;
            var beforeStart = Stopwatch.GetTimestamp();
            await Task.Delay(LookInterval, cancellationToken).ConfigureAwait(false);
            run._load = new BotTestLoadGuard(GetShare(Environment.CpuUsage.TotalTime - before, Stopwatch.GetElapsedTime(beforeStart)));
            var characterClass = BotTestSettings.GetClasses(world.Configuration).FirstOrDefault(c => c.Number == settings.ClassNumber)
                ?? throw new ArgumentException("This class can't be created.", nameof(settings));
            var map = settings.MapNumber is { } number
                ? BotTestSettings.GetMaps(world.Configuration).FirstOrDefault(m => m.Number == number) ?? throw new ArgumentException("A bot can't start on this map.", nameof(settings))
                : null;
            (run._loginName, run.CharacterName) = await BotGenerator.CreateForTestAsync(world, characterClass, settings.Level, map, 1, cancellationToken).ConfigureAwait(false);
            if (!await run._bots.SpawnBotAsync(world, run._loginName).ConfigureAwait(false))
            {
                throw new InvalidOperationException("The bot couldn't enter its world.");
            }

            run.Watch(run._bots.Bots.First());
            foreach (var item in run._bot!.SelectedCharacter!.Inventory!.Items)
            {
                run._firstItems.Add(item.GetId());
            }

            run.Look();
            run.Keep();
            run._work = Task.Run(run.WorkAsync, CancellationToken.None);
            return run;
        }
        catch
        {
            await run.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// Ends the run. What it found stays readable.
    /// </summary>
    /// <returns>The task.</returns>
    public async ValueTask StopAsync()
    {
        if (this.IsRunning && this.End == BotTestEnd.None)
        {
            this.End = BotTestEnd.Stopped;
        }

        await this._stop.CancelAsync().ConfigureAwait(false);
        if (this._work is { } work)
        {
            await work.ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) != 0)
        {
            return;
        }

        await this.StopAsync().ConfigureAwait(false);
        await this.LeaveWorldAsync().ConfigureAwait(false);
        this._stop.Dispose();
    }

    private async Task WorkAsync()
    {
        try
        {
            var keepEvery = this._settings.Duration / 10;
            var nextKeep = keepEvery;
            var processor = Environment.CpuUsage.TotalTime;
            while (!this._stop.IsCancellationRequested && Stopwatch.GetElapsedTime(this._start) < this._settings.Duration)
            {
                var lookStart = Stopwatch.GetTimestamp();
                await Task.Delay(LookInterval, this._stop.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                var waited = Stopwatch.GetElapsedTime(lookStart);
                await this.CareForBotAsync().ConfigureAwait(false);
                this.Look();
                if (this.Elapsed >= nextKeep)
                {
                    nextKeep += keepEvery;
                    this.Keep();
                }

                var needed = Environment.CpuUsage.TotalTime;
                var load = this._stop.IsCancellationRequested ? BotTestEnd.None
                    : this._load!.Look(GetShare(needed - processor, Stopwatch.GetElapsedTime(lookStart)), waited - LookInterval);
                processor = needed;
                if (load != BotTestEnd.None && EndsOnLoad)
                {
                    this.End = load;
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            this._problems.CreateLogger<BotTestRun>().LogError(ex, "The run ended early.");
            this.End = BotTestEnd.Failed;
        }
        finally
        {
            if (this.End == BotTestEnd.None)
            {
                this.End = BotTestEnd.TimeOver;
            }

            this.Look();
            this.Keep();
            await this.LeaveWorldAsync().ConfigureAwait(false);
        }
    }

    /// <summary>What the bot feature does for its bots every minute: a new class needs a new login, and so does a broken bot.</summary>
    private async ValueTask CareForBotAsync()
    {
        if (this._world is not { } world)
        {
            return;
        }

        if (this._bot is { } bot && (bot.AwaitsMasterRestart || bot.AwaitsFaultRestart))
        {
            await this._bots.RestartBotAsync(world, bot).ConfigureAwait(false);
        }

        await this._bots.RespawnDisconnectedAsync(world).ConfigureAwait(false);
        if (this._bots.Bots.FirstOrDefault() is { } current && !ReferenceEquals(current, this._bot))
        {
            this.Watch(current);
        }
    }

    private void Watch(BotPlayer bot)
    {
        this._bot = bot;
        this._lastExperience = bot.SelectedCharacter?.Experience ?? 0;
        bot.Died += (_, _) => Interlocked.Increment(ref this._deaths);
    }

    private void Look()
    {
        this.Elapsed = Stopwatch.GetElapsedTime(this._start);
        if (this._bot is not { SelectedCharacter: { Inventory: { } inventory } character, Attributes: { } attributes } bot)
        {
            return;
        }

        var experience = character.Experience + character.MasterExperience;
        this._experience += experience >= this._lastExperience ? experience - this._lastExperience : experience;
        this._lastExperience = experience;
        var items = inventory.Items.ToList();
        Volatile.Write(ref this._latest, new BotTestSample(
            this.Elapsed,
            (int)attributes[Stats.Level],
            (int)attributes[Stats.Resets],
            this._experience,
            this._kills.GetKills(this.CharacterName),
            bot.Money,
            items.Count(item => item.ItemSlot > InventoryConstants.LastEquippableItemSlotIndex),
            items.Count(item => !this._firstItems.Contains(item.GetId())),
            Volatile.Read(ref this._deaths),
            bot.CurrentMap?.Definition.Name.ToString() ?? string.Empty,
            bot.Position.X,
            bot.Position.Y,
            !bot.IsAlive ? BotTestActivity.Dead
                : DateTime.UtcNow - bot.LastAttackUtc < TimeSpan.FromSeconds(2) ? BotTestActivity.Fighting
                : bot.IsWalking ? BotTestActivity.Walking
                : BotTestActivity.Standing));
    }

    private static double GetShare(TimeSpan processorTime, TimeSpan time)
        => processorTime.TotalMilliseconds / Math.Max(time.TotalMilliseconds, 1) / Environment.ProcessorCount;

    private void Keep()
    {
        if (this.Latest is { } latest)
        {
            lock (this._sync)
            {
                if (this._samples.LastOrDefault() != latest)
                {
                    this._samples.Add(latest);
                }
            }
        }
    }

    private async ValueTask LeaveWorldAsync()
    {
        if (Interlocked.Exchange(ref this._world, null) is not { } world)
        {
            return;
        }

        using var visit = world.Scope.Enter();
        try
        {
            await this._bots.StopAllAsync().ConfigureAwait(false);
        }
        finally
        {
            this._bot = null;
            await world.DisposeAsync().ConfigureAwait(false);
        }
    }
}
