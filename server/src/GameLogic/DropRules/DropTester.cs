// <copyright file="DropTester.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.DropRules;

using System.Threading;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Crywolf;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.Interfaces;

/// <summary>
/// Tries what a monster would drop, with the drop generator, the rates, the events and the drop rules of a running
/// game server. The items are temporary: they get no serial, belong to no persistence context, are put on no map and
/// are neither logged nor announced to plug-ins.
/// </summary>
/// <remarks>
/// It is a kill by one player without a party, own bonuses, quests or drop groups of the character.
/// It has its own drop generator, because the server's one keeps some settings from the start of the server.
/// </remarks>
public sealed class DropTester
{
    /// <summary>
    /// The most kills of one test.
    /// </summary>
    public const int MaximumKills = 1000;

    private readonly IGameContext _gameContext;
    private readonly IRandomizer _randomizer;

    /// <summary>
    /// Initializes a new instance of the <see cref="DropTester"/> class.
    /// </summary>
    /// <param name="gameContext">The context of the game server whose saved settings are tried.</param>
    /// <param name="randomizer">The randomizer; the one of the game by default.</param>
    public DropTester(IGameContext gameContext, IRandomizer? randomizer = null)
    {
        this._gameContext = gameContext;
        this._randomizer = randomizer ?? Rand.GetRandomizer();
    }

    /// <summary>
    /// Gets the maps on which a monster can be tried: the ones where it lives, or all maps when it has no fixed place
    /// (for example the monsters of invasions).
    /// </summary>
    /// <param name="configuration">The game configuration.</param>
    /// <param name="monster">The monster.</param>
    /// <returns>The maps.</returns>
    public static IReadOnlyList<GameMapDefinition> GetMaps(GameConfiguration configuration, MonsterDefinition monster)
    {
        var maps = configuration.Maps.Where(map => map.IsActive).OrderBy(map => map.Number).ThenBy(map => map.Discriminator).ToList();
        var homes = maps.Where(map => map.MonsterSpawns.Any(spawn => spawn.MonsterDefinition?.Number == monster.Number)).ToList();
        return homes.Count > 0 ? homes : maps;
    }

    /// <summary>
    /// Determines whether the drops on a map can be tried. In Chaos Castle a round has a fixed number of jewels instead
    /// of drops per kill.
    /// </summary>
    /// <param name="configuration">The game configuration.</param>
    /// <param name="map">The map.</param>
    /// <returns><see langword="true"/>, when they can be tried.</returns>
    public static bool IsSupported(GameConfiguration configuration, GameMapDefinition map)
        => GetMiniGameType(configuration, map) is not MiniGameType.ChaosCastle;

    /// <summary>
    /// Tries a number of kills.
    /// </summary>
    /// <param name="monster">The monster.</param>
    /// <param name="map">The map.</param>
    /// <param name="characterLevel">The level of the character; it matters for the Zen.</param>
    /// <param name="kills">The number of kills, at most <see cref="MaximumKills"/>.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>What the kills would drop.</returns>
    public async ValueTask<DropTestResult> RunAsync(MonsterDefinition monster, GameMapDefinition map, int characterLevel, int kills = MaximumKills, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(kills, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(kills, MaximumKills);
        ArgumentOutOfRangeException.ThrowIfLessThan(characterLevel, 1);
        var configuration = this._gameContext.Configuration;
        if (!IsSupported(configuration, map))
        {
            throw new NotSupportedException("The drops of this event don't come from single kills.");
        }

        var generator = new DefaultDropGenerator(configuration, this._randomizer) { GameContext = this._gameContext };
        var givesZen = AttackableNpcBase.GivesMoneyForKills(GetMiniGameType(configuration, map));
        var experience = this.GetExperience(monster, map, characterLevel);
        var minimumMultiplier = GetGlobalValue(configuration, Stats.RandomExperienceMinMultiplier);
        var maximumMultiplier = GetGlobalValue(configuration, Stats.RandomExperienceMaxMultiplier);
        var plugIns = this._gameContext.PlugInManager;
        var dropRules = plugIns.GetActivePlugInsOf<IMonsterItemDropPlugIn>().OfType<IItemDropRule>().ToList();
        var extraDrops = monster.ObjectKind == NpcObjectKind.Monster
            ? plugIns.GetActivePlugInsOf<IAttackableGotKilledPlugIn>().OfType<IExtraKillDrop>().ToList()
            : [];

        var lines = new Dictionary<(byte Group, short Number, byte Level, bool IsExcellent, string? AncientSet), DropTestItem>();
        long totalZen = 0;
        var killsWithZen = 0;
        var killsWithNothing = 0;
        for (var kill = 0; kill < kills; kill++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var gainedExperience = KillExperience.Randomize(experience, minimumMultiplier, maximumMultiplier, this._randomizer);
            var moneyExperience = KillMoney.ExperienceForMoney(gainedExperience, this._gameContext.ExperienceRate);
            var (generated, money) = await generator.GenerateKillDropsAsync(monster, moneyExperience, this._gameContext, map).ConfigureAwait(false);
            var items = generated.Where(item => !dropRules.Any(rule => rule.IsDropCancelled(this._gameContext, item, this._randomizer))).ToList();
            items.AddRange(extraDrops.Select(extra => extra.RollExtraDrop(this._gameContext, monster, this._randomizer)).OfType<Item>());

            var zen = givesZen ? money ?? 0 : 0;
            totalZen += zen;
            killsWithZen += zen > 0 ? 1 : 0;
            killsWithNothing += zen == 0 && items.Count == 0 ? 1 : 0;
            foreach (var item in items)
            {
                Count(lines, item);
            }
        }

        var sorted = lines.Values
            .OrderByDescending(line => line.Count)
            .ThenBy(line => line.Definition.Group)
            .ThenBy(line => line.Definition.Number)
            .ThenBy(line => line.Level)
            .ToList();
        return new DropTestResult(kills, sorted, totalZen, killsWithZen, killsWithNothing);
    }

    private static void Count(Dictionary<(byte Group, short Number, byte Level, bool IsExcellent, string? AncientSet), DropTestItem> lines, Item item)
    {
        if (item.Definition is not { } definition)
        {
            return;
        }

        var ancientSet = item.IsAncient() ? item.ItemSetGroups.First(set => set.AncientSetDiscriminator > 0).ItemSetGroup : null;
        var key = (definition.Group, definition.Number, item.Level, item.IsExcellent(), ancientSet?.Name.ValueInNeutralLanguage);
        if (!lines.TryGetValue(key, out var line))
        {
            line = new DropTestItem(definition, item.Level, item.IsExcellent(), ancientSet);
            lines.Add(key, line);
        }

        line.Add(item);
    }

    private static MiniGameType? GetMiniGameType(GameConfiguration configuration, GameMapDefinition map)
        => configuration.MiniGameDefinitions?
            .FirstOrDefault(game => game.Entrance?.Map is { } gameMap && gameMap.Number == map.Number && gameMap.Discriminator == map.Discriminator)?.Type;

    private static float GetGlobalValue(GameConfiguration configuration, HNMO.AttributeSystem.AttributeDefinition attribute)
        => configuration.GlobalBaseAttributeValues?.Where(value => value.Definition == attribute).Sum(value => value.Value) ?? 0;

    /// <summary>
    /// Gets the experience of a kill like <see cref="PlayerExperience.CalculateAfterKillAsync"/>, for a player without
    /// own bonuses.
    /// </summary>
    private double GetExperience(MonsterDefinition monster, GameMapDefinition map, int characterLevel)
    {
        var monsterLevel = monster.Attributes.FirstOrDefault(attribute => attribute.AttributeDefinition == Stats.Level)?.Value ?? 0;
        var experience = KillExperience.CalculateBase(monsterLevel, characterLevel);
        experience *= this._gameContext.ExperienceRate;
        experience *= BonusEventsPlugIn.GetHappyHourMultiplier(this._gameContext);
        experience *= CrywolfPlugIn.GetExperienceMultiplier(this._gameContext);
        experience *= map.ExpMultiplier;
        foreach (var rule in this._gameContext.PlugInManager.GetActivePlugInsOf<IExperienceCalculationPlugIn>().OfType<IMapExperienceRule>())
        {
            experience *= rule.GetExperienceFactor(this._gameContext, map.Number);
        }

        return experience;
    }
}
