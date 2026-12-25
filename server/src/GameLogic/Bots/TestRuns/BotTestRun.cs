// <copyright file="BotTestRun.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots.TestRuns;

using System.Diagnostics;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.Pathfinding;
using Microsoft.Extensions.Logging;

/// <summary>
/// A test run: one bot or many play in their own world (see <see cref="BotTestWorld"/>), and what they reached and what went
/// wrong is written down.
/// </summary>
public sealed class BotTestRun : IAsyncDisposable
{
    /// <summary>How often the bots without a group look for one.</summary>
    private static readonly TimeSpan GroupInterval = TimeSpan.FromMinutes(1);

    /// <summary>In a shorter run a bot may not have come to its first monster yet.</summary>
    private static readonly TimeSpan ShortestFairTime = TimeSpan.FromMinutes(2);

    private readonly BotTestProblemLog _problems;
    private readonly BotTestPartLog _partLog;
    private readonly BotTestSettings _settings;
    private readonly BotManager _bots = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly List<BotTestSample> _samples = [];
    private readonly List<BotTestParticipant> _participants = [];
    private readonly Lock _sync = new();
    private readonly long _start = Stopwatch.GetTimestamp();

    /// <summary>The world with its copy of all settings is big, so an ended run lets go of it and keeps only its report.</summary>
    private BotTestWorld? _world;
    private Task? _work;
    private Task _scripts = Task.CompletedTask;
    private BotTestFights? _fights;
    private IReadOnlyList<BotTestFightReport> _fightReport = [];
    private BotTestEvents? _events;
    private IReadOnlyList<BotTestEventReport> _eventReport = [];
    private int _disposed;
    private BotTestLoadGuard? _load;

    private BotTestRun(BotTestWorld world, BotTestSettings settings)
    {
        this._world = world;
        this._problems = world.Problems;
        this._partLog = world.PartLog;
        this.Speed = world.Speed;
        this._settings = settings;
    }

    /// <summary>Gets or sets how often the bots are looked at.</summary>
    internal static TimeSpan LookInterval { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>Gets or sets a value indicating whether a busy computer ends a run. Off in tests, whose computer is always busy.</summary>
    internal static bool EndsOnLoad { get; set; } = true;

    /// <summary>Gets when the run started.</summary>
    public DateTime StartedAtUtc { get; } = DateTime.UtcNow;

    /// <summary>Gets what the host chose.</summary>
    public BotTestSettings Settings => this._settings;

    /// <summary>Gets how many times faster than normal it runs.</summary>
    public int Speed { get; }

    /// <summary>Gets the bots.</summary>
    public IReadOnlyList<BotTestParticipant> Bots => this._participants;

    /// <summary>Gets the name of the first bot.</summary>
    public string CharacterName => this._participants.FirstOrDefault()?.CharacterName ?? string.Empty;

    /// <summary>Gets how each part of the game went so far.</summary>
    public IReadOnlyList<BotTestPartReport> Parts => this._partLog.GetReport(this._settings.Parts);

    /// <summary>Gets how each class did against each other one, in a run of fights in pairs.</summary>
    public IReadOnlyList<BotTestFightReport> Fights => this._fights?.GetReport() ?? this._fightReport;

    /// <summary>Gets how each event went, in a run of events.</summary>
    public IReadOnlyList<BotTestEventReport> Events => this._events?.GetReport() ?? this._eventReport;

    /// <summary>Gets how fast the classes level up; empty, if that isn't what the run is about.</summary>
    public IReadOnlyList<BotTestLevelReport> Levels => this._settings.IsLevelRun ? BotTestLevels.GetReport(this._settings, this._participants, this.Speed) : [];

    /// <summary>Gets a value indicating whether the bots still play.</summary>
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

    /// <summary>Gets how far the first bot got, once a tenth of the run.</summary>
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

    /// <summary>Gets how far the first bot is now, or was at the end.</summary>
    public BotTestSample? Latest => this._participants.FirstOrDefault()?.Latest;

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
            BotsPerClass = Math.Clamp(settings.BotsPerClass, 1, BotTestSettings.MaximumBotsPerClass),
            Parts = settings.IsPairRun ? BotTestParts.Pairs 
                : settings.IsEventRun ? BotTestParts.EventRun
                : settings.IsLevelRun ? BotTestParts.LevelRun | BotTestParts.ByThemselves
                : (settings.Parts & BotTestSettings.AvailableParts) | BotTestParts.Hunt,
            TargetLevel = Math.Clamp(settings.TargetLevel, 2, world.Configuration.MaximumLevel),
            FightsPerPair = Math.Clamp(settings.FightsPerPair, 1, BotTestSettings.MaximumFightsPerPair),
        };
        if (settings.IsLevelRun && settings.TargetLevel <= settings.Level)
        {
            throw new ArgumentException("The goal has to be above the level at the start.", nameof(settings));
        }

        world.Parts = settings.Parts;
        var run = new BotTestRun(world, settings);
        try
        {
            var before = Environment.CpuUsage.TotalTime;
            var beforeStart = Stopwatch.GetTimestamp();
            await Task.Delay(LookInterval, cancellationToken).ConfigureAwait(false);
            run._load = new BotTestLoadGuard(GetShare(Environment.CpuUsage.TotalTime - before, Stopwatch.GetElapsedTime(beforeStart)));
            var classes = BotTestSettings.GetClasses(world.Configuration).Where(c => settings.ClassNumbers.Contains(c.Number)).ToList();
            if (classes.Count == 0 || classes.Count != settings.ClassNumbers.Distinct().Count())
            {
                throw new ArgumentException("This class can't be created.", nameof(settings));
            }

            var map = settings.MapNumber is { } number
                ? BotTestSettings.GetMaps(world.Configuration).FirstOrDefault(m => m.Number == number) ?? throw new ArgumentException("A bot can't start on this map.", nameof(settings))
                : null;
            (GameMapDefinition Map, IReadOnlyList<Point> Places) ground = default;
            if (settings.IsPairRun)
            {
                if (classes.Count < 2)
                {
                    throw new ArgumentException("A fight needs two classes.", nameof(settings));
                }

                ground = BotTestFights.FindGround(world);
                map = ground.Map;

                // The settings are this run's own copy: only the bots fight on this map.
                foreach (var spawn in map.MonsterSpawns.Where(spawn => spawn.MonsterDefinition?.ObjectKind == NpcObjectKind.Monster).ToList())
                {
                    map.MonsterSpawns.Remove(spawn);
                }
            }

            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (settings.IsEventRun)
            {
                run._events = await run.AddEventBotsAsync(world, classes, names, cancellationToken).ConfigureAwait(false);
            }

            for (var i = 0; i < settings.BotsPerClass && !settings.IsEventRun; i++)
            {
                foreach (var characterClass in classes)
                {
                    await run.AddBotAsync(world, characterClass, map, settings.Level, names, i, cancellationToken).ConfigureAwait(false);
                }
            }

            if (settings.Parts.HasFlag(BotTestParts.Groups))
            {
                await run._bots.FormPartiesAsync(world).ConfigureAwait(false);
            }

            if (settings.IsPairRun)
            {
                run._fights = new BotTestFights(world, run._participants, settings, ground);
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

    /// <summary>Every event gets bots of its own: as many of each class as the host chose, and not more than may enter.</summary>
    private async ValueTask<BotTestEvents> AddEventBotsAsync(BotTestWorld world, IReadOnlyList<CharacterClass> classes, ISet<string> names, CancellationToken cancellationToken)
    {
        var guests = new List<(MiniGameType Type, MiniGameDefinition? Definition, IReadOnlyList<BotTestParticipant> Bots)>();
        foreach (var type in BotTestSettings.AvailableEvents.Where(this._settings.Events.Contains))
        {
            // The usual limits count when a class with them is there. A level which only fits the lower limits of the others
            // is theirs alone.
            var allowed = classes;
            var definition = BotTestEvents.FindDefinition(world.Configuration, type, this._settings.Level, classes.All(c => c.IsSpecialClass()));
            if (definition is null && classes.Where(c => c.IsSpecialClass()).ToList() is { Count: > 0 } special)
            {
                allowed = special;
                definition = BotTestEvents.FindDefinition(world.Configuration, type, this._settings.Level, true);
            }

            var first = this._participants.Count;
            var count = definition is null ? 0 : Math.Min(allowed.Count * this._settings.BotsPerClass, definition.MaximumPlayerCount);
            for (var i = 0; i < count; i++)
            {
                var characterClass = allowed[i % allowed.Count];
                await this.AddBotAsync(world, characterClass, null, BotTestEvents.FitLevel(definition!, this._settings.Level, characterClass.IsSpecialClass()), names, i / allowed.Count, cancellationToken).ConfigureAwait(false);
            }

            guests.Add((type, definition, this._participants.Skip(first).ToList()));
        }

        return guests.Count > 0
            ? new BotTestEvents(world, guests)
            : throw new ArgumentException("No event was chosen.", nameof(this._settings));
    }

    private async ValueTask AddBotAsync(BotTestWorld world, CharacterClass characterClass, GameMapDefinition? map, int level, ISet<string> names, int indexInClass, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var participant = new BotTestParticipant(characterClass.Name.ToString()!);
        this._problems.WorkFor(participant);

        // Every second elf helps the others; without one, the bots make no groups.
        var isHelper = this._settings.Parts.HasFlag(BotTestParts.Groups) && indexInClass % 2 == 0;
        (participant.LoginName, participant.CharacterName) = await BotGenerator.CreateForTestAsync(world, characterClass, level, map, this._participants.Count + 1, names, isHelper, this._settings.EndsByItself, cancellationToken).ConfigureAwait(false);
        if (!await this._bots.SpawnBotAsync(world, participant.LoginName).ConfigureAwait(false)
            || this._bots.Bots.FirstOrDefault(bot => bot.Account?.LoginName == participant.LoginName) is not { } bot)
        {
            throw new InvalidOperationException("The bot couldn't enter its world.");
        }

        // Between its fights, before and after its event it waits.
        bot.IsPaused = this._settings.EndsByItself;
        participant.Watch(bot);
        this._participants.Add(participant);
    }

    private async Task WorkAsync()
    {
        try
        {
            var script = new BotTestScript(this._world!, this._participants, this._settings.Duration);
            var nextGroups = GroupInterval;
            var keepEvery = this._settings.Duration / 10;
            var nextKeep = keepEvery;
            var processor = Environment.CpuUsage.TotalTime;
            if (this._fights is { } fights)
            {
                this._scripts = fights.PlayAsync(this._stop.Token);
            }
            else if (this._events is { } events)
            {
                this._scripts = events.PlayAsync(this._stop.Token);
            }

            while (!this._stop.IsCancellationRequested && Stopwatch.GetElapsedTime(this._start) < this._settings.Duration)
            {
                var lookStart = Stopwatch.GetTimestamp();
                await Task.Delay(LookInterval, this._stop.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                var waited = Stopwatch.GetElapsedTime(lookStart);
                await this.CareForBotsAsync().ConfigureAwait(false);
                this.Look();
                if (this.Elapsed >= nextGroups && this._settings.Parts.HasFlag(BotTestParts.Groups))
                {
                    nextGroups += GroupInterval;
                    await this._bots.FormPartiesAsync(this._world!).ConfigureAwait(false);
                }

                if (this._settings.EndsByItself && this._scripts.IsCompleted)
                {
                    if (!this._stop.IsCancellationRequested)
                    {
                        this.End = this._scripts.IsCompletedSuccessfully ? BotTestEnd.Done : BotTestEnd.Failed;
                    }

                    break;
                }

                if (this._settings.IsLevelRun && this._participants.TrueForAll(bot => bot.GetTimeTo(this._settings.TargetLevel) is not null))
                {
                    this.End = BotTestEnd.Done;
                    break;
                }

                if (this._scripts.IsCompleted)
                {
                    // Beside the looks: a trade or a quest waits for its bots.
                    this._scripts = script.PlayAsync(this.Elapsed, this._stop.Token).AsTask();
                }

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

            await this._stop.CancelAsync().ConfigureAwait(false);
            await this._scripts.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            this.Look();
            this.Keep();
            if (this.End == BotTestEnd.TimeOver && this.Elapsed >= ShortestFairTime && !this._settings.EndsByItself && this._world is { } world)
            {
                this._participants.ForEach(bot => bot.LookBack(world));
            }

            await this.LeaveWorldAsync().ConfigureAwait(false);
        }
    }

    /// <summary>What the bot feature does for its bots every minute: a new class needs a new login, and so does a broken bot.</summary>
    private async ValueTask CareForBotsAsync()
    {
        if (this._world is not { } world)
        {
            return;
        }

        foreach (var participant in this._participants.Where(p => p.Bot is { IsPaused: false } bot && (bot.AwaitsMasterRestart || bot.AwaitsFaultRestart)))
        {
            await this.RestartAsync(world, participant).ConfigureAwait(false);
        }

        await this._bots.RespawnDisconnectedAsync(world).ConfigureAwait(false);
        var current = this._bots.Bots.Where(bot => bot.Account is not null).ToDictionary(bot => bot.Account!.LoginName, StringComparer.Ordinal);
        foreach (var participant in this._participants)
        {
            if (current.TryGetValue(participant.LoginName, out var bot) && !ReferenceEquals(bot, participant.Bot))
            {
                bot.IsPaused = this._settings.EndsByItself;
                participant.Watch(bot);
            }
        }
    }

    private async ValueTask RestartAsync(BotTestWorld world, BotTestParticipant participant)
    {
        this._problems.WorkFor(participant);
        await this._bots.RestartBotAsync(world, participant.Bot!).ConfigureAwait(false);
    }

    private void Look()
    {
        this.Elapsed = Stopwatch.GetElapsedTime(this._start);
        if (this._world is { } world)
        {
            this._participants.ForEach(bot => bot.Look(world, this.Elapsed));
        }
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

        this._fightReport = this.Fights;
        this._fights = null;
        this._eventReport = this.Events;
        this._events = null;
        world.PartLog.Close();
        using var visit = world.Scope.Enter();
        try
        {
            await this._bots.StopAllAsync().ConfigureAwait(false);
        }
        finally
        {
            this._participants.ForEach(static bot => bot.Watch(null));
            await world.DisposeAsync().ConfigureAwait(false);
        }
    }
}
