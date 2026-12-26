// <copyright file="BotTestSettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots.TestRuns;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.Arena;

/// <summary>
/// What the host chose for a test run.
/// </summary>
/// <param name="ClassNumbers">The numbers of the character classes.</param>
/// <param name="BotsPerClass">How many bots of each class play.</param>
/// <param name="Level">The level they start with.</param>
/// <param name="MapNumber">The number of the map they start on; <c>null</c> for the home of their class.</param>
/// <param name="Duration">How long the run takes.</param>
/// <param name="Parts">What is tried.</param>
public sealed record BotTestSettings(IReadOnlyList<byte> ClassNumbers, int BotsPerClass, int Level, short? MapNumber, TimeSpan Duration, BotTestParts Parts)
{
    /// <summary>The shortest run.</summary>
    public static readonly TimeSpan MinimumDuration = TimeSpan.FromMinutes(1);

    /// <summary>The longest run.</summary>
    public static readonly TimeSpan MaximumDuration = TimeSpan.FromHours(2);

    /// <summary>
    /// The highest speed of a levelling run. Up to it the bots kill as many monsters per hour of play as at normal speed
    /// (13.2 instead of 13.8 a minute); at x20 it is a seventh less, and the times would be too long.
    /// </summary>
    public const int MaximumLevelSpeed = 10;

    /// <summary>The most bots of one class.</summary>
    public const int MaximumBotsPerClass = 10;

    /// <summary>
    /// Initializes a new instance of the <see cref="BotTestSettings"/> class for a quick run with one bot.
    /// </summary>
    /// <param name="classNumber">The number of the character class.</param>
    /// <param name="level">The level it starts with.</param>
    /// <param name="mapNumber">The number of the map it starts on; <c>null</c> for the home of its class.</param>
    /// <param name="duration">How long the run takes.</param>
    public BotTestSettings(byte classNumber, int level, short? mapNumber, TimeSpan duration)
        : this([classNumber], 1, level, mapNumber, duration, BotTestParts.ByThemselves)
    {
    }

    /// <summary>The most fights of two classes with each other.</summary>
    public const int MaximumFightsPerPair = 50;

    /// <summary>Gets how often two classes fight each other, in a run of fights in pairs.</summary>
    public int FightsPerPair { get; init; } = 6;

    /// <summary>Gets a value indicating whether the bots drink healing potions in these fights.</summary>
    public bool AllowsHealingPotions { get; init; }

    /// <summary>Gets a value indicating whether every class fights every other one in pairs.</summary>
    public bool IsPairRun => this.Parts.HasFlag(BotTestParts.Pairs);

    /// <summary>Gets the events which are played, in a run of events.</summary>
    public IReadOnlyList<MiniGameType> Events { get; init; } = [];

    /// <summary>Gets a value indicating whether bots play events and nothing else.</summary>
    public bool IsEventRun => this.Parts.HasFlag(BotTestParts.EventRun);

    /// <summary>Gets a value indicating whether the run follows a list, and the bots do nothing before and after their turn.</summary>
    public bool EndsByItself => this.IsPairRun || this.IsEventRun;

    /// <summary>Gets the level which the bots shall reach, in a run about levelling up.</summary>
    public int TargetLevel { get; init; }

    /// <summary>Gets a value indicating whether the run ends when every bot has reached a level.</summary>
    public bool IsLevelRun => this.Parts.HasFlag(BotTestParts.LevelRun);

    /// <summary>Gets a value indicating whether one bot plays alone, without a goal.</summary>
    public bool IsQuickRun => !this.IsBigRun && !this.EndsByItself && !this.IsLevelRun;

    /// <summary>Gets the events which bots can play.</summary>
    public static IReadOnlyList<MiniGameType> AvailableEvents => BotTestEvent.Types;

    /// <summary>Gets a value indicating whether many bots play, not one.</summary>
    public bool IsBigRun => !this.EndsByItself && !this.IsLevelRun && (this.ClassNumbers.Count * this.BotsPerClass > 1 || this.Parts != BotTestParts.ByThemselves);

    /// <summary>Gets the parts which can be tried in this season: the Arena refuses trades to everybody.</summary>
    public static BotTestParts AvailableParts => ArenaRules.Active ? BotTestParts.All & ~BotTestParts.Trade : BotTestParts.All;

    /// <summary>
    /// Gets the classes a bot can start with.
    /// </summary>
    /// <param name="configuration">The game settings.</param>
    /// <returns>The classes which players can create, by their number.</returns>
    public static IReadOnlyList<CharacterClass> GetClasses(GameConfiguration configuration)
        => [.. configuration.CharacterClasses.Where(c => c is { CanGetCreated: true, IsActive: true, HomeMap.IsActive: true }).OrderBy(c => c.Number)];

    /// <summary>
    /// Gets the maps a bot can start on.
    /// </summary>
    /// <param name="configuration">The game settings.</param>
    /// <returns>The maps with monsters of their own and a gate, by their number. Maps of events aren't among them.</returns>
    public static IReadOnlyList<GameMapDefinition> GetMaps(GameConfiguration configuration)
    {
        var eventMaps = configuration.MiniGameDefinitions.Select(game => game.Entrance?.Map).Where(map => map is not null).ToHashSet();
        return [.. configuration.Maps
            .Where(map => map.IsActive
                && !eventMaps.Contains(map)
                && map.ExitGates.Any(gate => gate.IsSpawnGate)
                && map.MonsterSpawns.Any(spawn => spawn.SpawnTrigger == SpawnTrigger.Automatic && spawn.MonsterDefinition?.ObjectKind == NpcObjectKind.Monster))
            .OrderBy(map => map.Number)];
    }
}
