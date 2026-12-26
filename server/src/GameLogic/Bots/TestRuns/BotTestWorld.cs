// <copyright file="BotTestWorld.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots.TestRuns;

using System.ComponentModel.Design;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using HNMO.Pathfinding;
using HNMO.Persistence;
using HNMO.PlugIns;

/// <summary>
/// The small world of a test run: the game with the host's own settings, but only in memory and without any player.
/// </summary>
/// <remarks>
/// It has its own maps, monsters, parties and accounts. Nobody of the real servers can enter it, and what happens in it goes
/// nowhere: no database, no save folder, no hub (see <see cref="BotTestPlugIns"/>). When the run ends, or the whole server
/// stops, nothing is left which would have to be taken back. That's also why it can run faster: only its own maps do.
/// </remarks>
public sealed class BotTestWorld : GameContext
{
    /// <summary>The highest speed of a run.</summary>
    public const int MaximumSpeed = 100;

    private BotTestWorld(GameConfiguration configuration, IPersistenceContextProvider memory, MapInitializer mapInitializer, BotTestProblemLog problems, PlugInManager plugInManager, DefaultDropGenerator dropGenerator, int speed, BotConfiguration? botSettings, TestWorldScope scope)
        : base(configuration, memory, mapInitializer, problems, plugInManager, dropGenerator, new ConfigurationChangeMediator())
    {
        this.Speed = speed;
        this.Problems = problems;
        this.PartLog = new BotTestPartLog(problems);
        this.BotSettings = botSettings;
        this.Scope = scope;
        this.Clock = speed > 1 ? new BotTestClock(speed) : TimeProvider.System;
        dropGenerator.GameContext = this;
        plugInManager.RegisterPlugInAtPlugInPoint<IAttackableGotKilledPlugIn>(this.Kills);
        var fightRules = new BotTestFightRules();
        plugInManager.RegisterPlugInAtPlugInPoint<IAttackableGotHitPlugIn>(fightRules);
        plugInManager.RegisterPlugInAtPlugInPoint<IPlayerKillPenaltyExemptionPlugIn>(fightRules);
        this.GameMapCreated += (_, map) => map.TestSpeed = this.Speed;

        // An event keeps its time: its waves, its end and its monsters belong together.
        this.MiniGames.GameMapCreated += static (_, map) => map.TestSpeed = 1;
    }

    /// <summary>Gets how many times faster than normal the bots play here.</summary>
    public int Speed { get; }

    /// <summary>Gets what went wrong so far.</summary>
    public BotTestProblemLog Problems { get; }

    /// <summary>Gets or sets what the bots try here.</summary>
    internal BotTestParts Parts { get; set; } = BotTestParts.ByThemselves;

    /// <summary>Gets how the parts went so far.</summary>
    internal BotTestPartLog PartLog { get; }

    /// <summary>Gets the mark of all code of this world: it keeps the data which there is once per program apart.</summary>
    internal TestWorldScope Scope { get; }

    /// <summary>Gets the clock the bots plan with.</summary>
    internal TimeProvider Clock { get; }

    /// <summary>Gets the host's settings for bots, which count here as well.</summary>
    internal BotConfiguration? BotSettings { get; }

    /// <summary>Gets the counter of the killed monsters.</summary>
    internal BotTestKillCounter Kills { get; } = new();

    /// <summary>
    /// Creates a world.
    /// </summary>
    /// <param name="configuration">
    /// The game settings. They must be a copy which belongs to this world alone, made of the objects of <paramref name="memory"/>.
    /// </param>
    /// <param name="memory">Keeps the accounts of this world, in memory only.</param>
    /// <param name="speed">How many times faster than normal the bots play (1 to <see cref="MaximumSpeed"/>).</param>
    /// <returns>The world. Dispose it when the run ended.</returns>
    public static BotTestWorld Create(GameConfiguration configuration, IPersistenceContextProvider memory, int speed)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(memory);
        if (!memory.IsInMemory)
        {
            throw new ArgumentException("A test run must not write to the database.", nameof(memory));
        }

        // The timers which start with the world keep the mark.
        var scope = new TestWorldScope();
        using var visit = scope.Enter();
        speed = Math.Clamp(speed, 1, MaximumSpeed);
        if (speed > 1 && configuration.RecoveryInterval > 0)
        {
            configuration.RecoveryInterval = Math.Max(20, configuration.RecoveryInterval / speed);
        }

        var problems = new BotTestProblemLog();
        var settings = configuration.PlugInConfigurations.Where(plugIn => BotTestPlugIns.IsAllowed(plugIn.TypeId)).ToList();

        // The saved settings of plug-ins name items, maps and so on by their id. They must be found in the copy.
        var references = new ByDataSourceReferenceHandler(new GameConfigurationCopySource(configuration, memory));
        var botSettings = configuration.PlugInConfigurations.FirstOrDefault(plugIn => plugIn.TypeId == typeof(BotFeaturePlugIn).GUID)
            ?.GetConfiguration<BotConfiguration>(references);
        var services = new ServiceContainer();
        services.AddService(typeof(IPersistenceContextProvider), memory);
        var plugInManager = new PlugInManager(settings, problems, services, references, IsPlugInAllowed);
        var dropGenerator = new DefaultDropGenerator(configuration, Rand.GetRandomizer());
        var mapInitializer = new MapInitializer(configuration, problems.CreateLogger<MapInitializer>(), dropGenerator, null);
        return new BotTestWorld(configuration, memory, mapInitializer, problems, plugInManager, dropGenerator, speed, botSettings, scope);
    }

    /// <summary>
    /// Gets how many times faster than normal a player plays, if it belongs to a test run.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <returns>1 for everybody else.</returns>
    internal static int GetSpeed(Player player)
        => player.GameContext is BotTestWorld ? player.CurrentMap?.TestSpeed ?? 1 : 1;

    /// <summary>
    /// Whether two traders are bots of the same test world. Bots can't trade anywhere else.
    /// </summary>
    /// <param name="one">The one.</param>
    /// <param name="other">The other.</param>
    /// <returns><c>true</c> when they are.</returns>
    internal static bool AreInSameWorld(ITrader one, ITrader other)
        => one is Player { GameContext: BotTestWorld world } && other is Player second && ReferenceEquals(second.GameContext, world);

    /// <summary>
    /// Whether the host left a part out of the test run to which a bot belongs.
    /// </summary>
    /// <param name="player">The bot.</param>
    /// <param name="part">The part.</param>
    /// <returns><c>false</c> for everybody outside of a test run.</returns>
    internal static bool IsLeftOut(Player player, BotTestParts part)
        => player.GameContext is BotTestWorld world && !world.Parts.HasFlag(part);

    /// <summary>
    /// Writes down that something worked for a bot of a test run. Does nothing for everybody else.
    /// </summary>
    /// <param name="player">The bot.</param>
    /// <param name="part">The part.</param>
    internal static void Worked(Player player, BotTestParts part) => (player.GameContext as BotTestWorld)?.PartLog.Work(part, player.Name);

    /// <summary>
    /// Writes down that something didn't work for a bot of a test run. Does nothing for everybody else.
    /// </summary>
    /// <param name="player">The bot.</param>
    /// <param name="part">The part.</param>
    /// <param name="fault">What went wrong.</param>
    /// <param name="details">What it was about.</param>
    internal static void Failed(Player player, BotTestParts part, string fault, string? details = null)
        => (player.GameContext as BotTestWorld)?.PartLog.Fail(part, player, fault, details);

    /// <summary>
    /// Finds the place where a bot starts on a map: a walkable tile of a gate through which players come in.
    /// </summary>
    /// <param name="map">The map.</param>
    /// <returns>The place, or <c>null</c> if nobody can stand at any of its gates.</returns>
    internal static Point? FindStart(GameMapDefinition map)
    {
        var terrain = new GameMapTerrain(map);
        foreach (var gate in map.ExitGates.OrderByDescending(gate => gate.IsSpawnGate))
        {
            for (int x = Math.Min(gate.X1, gate.X2); x <= Math.Max(gate.X1, gate.X2); x++)
            {
                for (int y = Math.Min(gate.Y1, gate.Y2); y <= Math.Max(gate.Y1, gate.Y2); y++)
                {
                    if (terrain.WalkMap[x, y])
                    {
                        return new Point((byte)x, (byte)y);
                    }
                }
            }
        }

        return null;
    }

    private static bool IsPlugInAllowed(Guid plugInId) => BotTestPlugIns.IsAllowed(plugInId) && HubFeatureGate.Default.IsPlugInAllowed(plugInId);
}
