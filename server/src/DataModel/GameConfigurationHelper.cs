// <copyright file="GameConfigurationHelper.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel;

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HNMO.AttributeSystem;
using HNMO.DataModel.Attributes;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Configuration.Quests;
using HNMO.DataModel.Entities;
using HNMO.PlugIns;
using Nito.Disposables.Internals;

/// <summary>
/// Helper functions to access data of the <see cref="GameConfiguration"/> in a more generic way.
/// </summary>
public static class GameConfigurationHelper
{
    /// <summary>
    /// A dictionary which offers function for each possible configuration type
    /// included in a <see cref="GameConfiguration"/> composition root.
    /// </summary>
    public static readonly IReadOnlyDictionary<Type, Func<GameConfiguration, IEnumerable>> Enumerables = new Dictionary<Type, Func<GameConfiguration, IEnumerable>>
    {
        { typeof(GameConfiguration), c => Enumerable.Repeat(c, 1) },
        { typeof(ItemDefinition), c => c.Items },
        { typeof(ItemOptionDefinition), c => c.ItemOptions },
        {
            typeof(IncreasableItemOption), c => c.ItemOptions.SelectMany(o => o.PossibleOptions)
        },
        { typeof(ItemSetGroup), c => c.ItemSetGroups },
        { typeof(ItemOfItemSet), c => c.ItemSetGroups.SelectMany(o => o.Items) },
        { typeof(ItemLevelBonusTable), c => c.ItemLevelBonusTables },
        { typeof(LevelBonus), c => c.ItemLevelBonusTables.SelectMany(i => i.BonusPerLevel) },
        { typeof(WeightedValueTable), c => c.WeightedValueTables },
        { typeof(WeightedValue), c => c.WeightedValueTables.SelectMany(t => t.Values) },
        { typeof(ItemStatProfile), c => c.ItemStatProfiles },
        { typeof(ItemStatTerms), c => c.ItemStatProfiles.SelectMany(p => p.StatTerms) },
        { typeof(ItemRequirementFormula), c => c.ItemStatProfiles.SelectMany(p => p.RequirementFormulas) },
        { typeof(ItemPriceDefinition), c => c.ItemPriceDefinitions },
        { typeof(ItemLevelPrice), c => c.ItemPriceDefinitions.SelectMany(i => i.PricePerLevel) },
        { typeof(ItemOptionCombinationBonus), c => c.ItemOptionCombinationBonuses },
        { typeof(CombinationBonusRequirement), c => c.ItemOptionCombinationBonuses.SelectMany(b => b.Requirements) },
        {
            typeof(PowerUpDefinition), c => c.ItemOptionCombinationBonuses.Select(i => i.Bonus).WhereNotNull()
                .Concat(c.ItemOptions.SelectMany(o => o.PossibleOptions.Select(p => p.PowerUpDefinition).WhereNotNull()))
                .Concat(c.ItemOptions.SelectMany(o => o.PossibleOptions.SelectMany(p => p.LevelDependentOptions.Select(l => l.PowerUpDefinition).WhereNotNull())))
                .Concat(c.MagicEffects.SelectMany(m => m.PowerUpDefinitions))
                .Concat(c.MagicEffects.SelectMany(m => m.PowerUpDefinitionsPvp))
        },
        { typeof(ItemBasePowerUpDefinition), c => c.Items.SelectMany(i => i.BasePowerUpAttributes) },
        { typeof(ItemDropItemGroup), c => c.Items.SelectMany(i => i.DropItems) },
        { typeof(ItemOptionType), c => c.ItemOptionTypes },
        { typeof(ItemSlotType), c => c.ItemSlotTypes },
        { typeof(AttributeDefinition), c => c.Attributes },
        { typeof(StatAttributeDefinition), c => c.CharacterClasses.SelectMany(a => a.StatAttributes) },
        {
            typeof(AttributeRelationship), c => c.CharacterClasses.SelectMany(a => a.AttributeCombinations)
                .Concat(Enumerables![typeof(PowerUpDefinitionValue)](c).OfType<PowerUpDefinitionValue>().SelectMany(v => v.RelatedValues))
                .Concat(c.GlobalAttributeCombinations)
        },
        {
            typeof(ConstValueAttribute), c => c.CharacterClasses.SelectMany(a => a.BaseAttributeValues)
                .Concat(c.GlobalBaseAttributeValues)
        },
        { typeof(SkillComboDefinition), c => c.CharacterClasses.Select(a => a.ComboDefinition).WhereNotNull() },
        { typeof(SkillComboStep), c => c.CharacterClasses.Select(a => a.ComboDefinition).WhereNotNull().SelectMany(d => d.Steps) },
        { typeof(DropItemGroup), c => c.DropItemGroups },
        { typeof(CharacterClass), c => c.CharacterClasses },
        { typeof(JewelMix), c => c.JewelMixes },
        { typeof(MagicEffectDefinition), c => c.MagicEffects },
        {
            typeof(PowerUpDefinitionValue), c => c.MagicEffects.Select(e => e.Duration)
                .Concat(c.MagicEffects.Select(e => e.DurationPvp))
                .Concat(c.MagicEffects.Select(e => e.Chance))
                .Concat(c.MagicEffects.Select(e => e.ChancePvp)).WhereNotNull()
                .Concat(Enumerables![typeof(PowerUpDefinition)](c).OfType<PowerUpDefinition>().Select(p => p.Boost).WhereNotNull())
        },
        { typeof(SimpleElement), c => Enumerables![typeof(PowerUpDefinitionValue)](c).OfType<PowerUpDefinitionValue>().Select(v => v.ConstantValue).WhereNotNull() },
        { typeof(MasterSkillRoot), c => c.MasterSkillRoots },
        { typeof(GameMapDefinition), c => c.Maps },
        { typeof(ExitGate), c => c.Maps.SelectMany(m => m.ExitGates) },
        { typeof(EnterGate), c => c.Maps.SelectMany(m => m.EnterGates) },
        { typeof(BattleZoneDefinition), c => c.Maps.Select(m => m.BattleZone).WhereNotNull() },
        { typeof(GameMapTerrainVariant), c => c.Maps.SelectMany(m => m.TerrainVariants) },
        {
            typeof(MonsterSpawnArea), c => c.Maps.SelectMany(m => m.MonsterSpawns)
                .Concat(c.MiniGameDefinitions.SelectMany(m => m.ChangeEvents).Select(e => e.SpawnArea).WhereNotNull())
        },
        {
            typeof(AttributeRequirement), c => c.Maps.SelectMany(m => m.MapRequirements)
                .Concat(c.Items.SelectMany(item => item.Requirements))
                .Concat(c.Skills.SelectMany(skill => skill.Requirements))
                .Concat(c.Skills.SelectMany(skill => skill.ConsumeRequirements))
        },
        { typeof(MonsterDefinition), c => c.Monsters },
        { typeof(ItemStorage), c => c.Monsters.Select(m => m.MerchantStore).WhereNotNull() },
        { typeof(ItemCrafting), c => c.Monsters.SelectMany(m => m.ItemCraftings) },
        { typeof(MonsterAttribute), c => c.Monsters.SelectMany(m => m.Attributes) },
        { typeof(QuestDefinition), c => c.Monsters.SelectMany(m => m.Quests) },
        { typeof(Skill), c => c.Skills },
        { typeof(WarpInfo), c => c.WarpList },
        { typeof(PlugInConfiguration), c => c.PlugInConfigurations },
        { typeof(MiniGameDefinition), c => c.MiniGameDefinitions },
        { typeof(MiniGameReward), c => c.MiniGameDefinitions.SelectMany(m => m.Rewards) },
        { typeof(MiniGameSpawnWave), c => c.MiniGameDefinitions.SelectMany(m => m.SpawnWaves) },
        { typeof(MiniGameChangeEvent), c => c.MiniGameDefinitions.SelectMany(m => m.ChangeEvents) },
        { typeof(MiniGameTerrainChange), c => c.MiniGameDefinitions.SelectMany(m => m.ChangeEvents).SelectMany(e => e.TerrainChanges) },
    }.AsReadOnly();

    /// <summary>
    /// Further objects whose saved changes have to reach the running game. They aren't in <see cref="Enumerables"/>, because
    /// that list also decides what the search and the general editors of the admin panel offer. A type which is in both lists
    /// has some of its objects here, for example the power-ups of a map.
    /// </summary>
    private static readonly IReadOnlyDictionary<Type, Func<GameConfiguration, IEnumerable>> FurtherEnumerables = new Dictionary<Type, Func<GameConfiguration, IEnumerable>>
    {
        { typeof(ItemOptionOfLevel), c => c.ItemOptions.SelectMany(o => o.PossibleOptions).SelectMany(o => o.LevelDependentOptions) },
        { typeof(PowerUpDefinition), GetFurtherPowerUps },
        { typeof(PowerUpDefinitionValue), c => GetFurtherPowerUps(c).Select(p => p.Boost).WhereNotNull() },
        { typeof(SimpleElement), c => GetFurtherPowerUps(c).Select(p => p.Boost?.ConstantValue).WhereNotNull() },
        {
            typeof(AttributeRelationship), c => c.Skills.SelectMany(s => s.AttributeRelationships)
                .Concat(GetFurtherPowerUps(c).SelectMany(p => p.Boost?.RelatedValues ?? []))
        },
        { typeof(SimpleCraftingSettings), c => c.Monsters.SelectMany(m => m.ItemCraftings).Select(i => i.SimpleCraftingSettings).WhereNotNull() },
        {
            typeof(ItemCraftingRequiredItem), c => c.Monsters.SelectMany(m => m.ItemCraftings)
                .SelectMany(i => i.SimpleCraftingSettings?.RequiredItems ?? [])
        },
        {
            typeof(ItemCraftingResultItem), c => c.Monsters.SelectMany(m => m.ItemCraftings)
                .SelectMany(i => i.SimpleCraftingSettings?.ResultItems ?? [])
        },
        { typeof(MasterSkillDefinition), c => c.Skills.Select(s => s.MasterDefinition).WhereNotNull() },
        { typeof(AreaSkillSettings), c => c.Skills.Select(s => s.AreaSkillSettings).WhereNotNull() },
        { typeof(Buff), c => c.Monsters.SelectMany(m => m.Buffs) },
        { typeof(QuestMonsterKillRequirement), c => c.Monsters.SelectMany(m => m.Quests).SelectMany(q => q.RequiredMonsterKills) },
        { typeof(QuestItemRequirement), c => c.Monsters.SelectMany(m => m.Quests).SelectMany(q => q.RequiredItems) },
        { typeof(QuestReward), c => c.Monsters.SelectMany(m => m.Quests).SelectMany(q => q.Rewards) },
        {
            typeof(Rectangle), c => c.Maps.Select(m => m.BattleZone).WhereNotNull()
                .SelectMany(z => new[] { z.Ground, z.LeftGoal, z.RightGoal }).WhereNotNull()
        },
        { typeof(DuelConfiguration), c => new[] { c.DuelConfiguration }.WhereNotNull() },
        { typeof(DuelArea), c => c.DuelConfiguration?.DuelAreas ?? [] },
        { typeof(CashShopConfiguration), c => new[] { c.CashShopConfiguration }.WhereNotNull() },
        { typeof(CashShopPackage), c => c.CashShopConfiguration?.Packages ?? [] },
        { typeof(CashShopProduct), c => c.CashShopConfiguration?.Packages.SelectMany(p => p.Products) ?? [] },
        { typeof(CastleSiegeConfiguration), c => new[] { c.CastleSiegeConfiguration }.WhereNotNull() },
        { typeof(CastleSiegeStateScheduleEntry), c => c.CastleSiegeConfiguration?.StateSchedule ?? [] },
        { typeof(CastleSiegeNpcDefinition), c => c.CastleSiegeConfiguration?.NpcDefinitions ?? [] },
        {
            typeof(CastleSiegeUpgradeDefinition), c => c.CastleSiegeConfiguration is { } siege
                ? siege.GateDefenseUpgrades.Concat(siege.GateLifeUpgrades).Concat(siege.StatueDefenseUpgrades).Concat(siege.StatueLifeUpgrades).Concat(siege.StatueRegenUpgrades)
                : []
        },
        {
            typeof(CastleSiegeZoneDefinition), c => c.CastleSiegeConfiguration is { } siege
                ? siege.AttackMachineZones.Concat(siege.DefenseMachineZones).Concat(new[] { siege.DefenseRespawnArea, siege.AttackRespawnArea }.WhereNotNull())
                : []
        },
    }.AsReadOnly();

    /// <summary>
    /// Determines whether objects of a type are found in a configuration by <see cref="GetObjectOfConfig(GameConfiguration, object?)"/>,
    /// so that a saved change of them reaches the running game.
    /// </summary>
    /// <param name="type">The type.</param>
    /// <returns><c>true</c>, if they are found.</returns>
    public static bool CanFind(Type type) => Enumerables.ContainsKey(type) || FurtherEnumerables.ContainsKey(type);

    /// <summary>
    /// Gets the objects of the specified type.
    /// </summary>
    /// <typeparam name="T">The type of the wanted objects.</typeparam>
    /// <param name="gameConfiguration">The game configuration.</param>
    /// <returns>The objects of the specified type.</returns>
    public static IEnumerable<T> GetObjectsOf<T>(this GameConfiguration gameConfiguration)
    {
        if (Enumerables.TryGetValue(typeof(T), out var enumerableGetter))
        {
            return enumerableGetter(gameConfiguration).OfType<T>();
        }

        return Enumerable.Empty<T>();
    }

    /// <summary>
    /// Gets the objects of the specified type.
    /// </summary>
    /// <param name="gameConfiguration">The game configuration.</param>
    /// <param name="type">The type of the wanted objects.</param>
    /// <returns>The objects of the specified type.</returns>
    public static IEnumerable<object> GetObjectsOf(this GameConfiguration gameConfiguration, Type type)
    {
        var objects = Enumerables.TryGetValue(type, out var enumerableGetter)
            ? enumerableGetter(gameConfiguration).OfType<object>()
            : [];
        return FurtherEnumerables.TryGetValue(type, out var furtherGetter)
            ? objects.Concat(furtherGetter(gameConfiguration).OfType<object>())
            : objects;
    }

    /// <summary>
    /// Gets the instance of <paramref name="other"/> which is referenced within
    /// the <paramref name="gameConfiguration"/> based on their equality.
    /// </summary>
    /// <typeparam name="T">The type of object.</typeparam>
    /// <param name="gameConfiguration">The game configuration.</param>
    /// <param name="other">The other instance of the same object, which may not
    /// be referenced by the <paramref name="gameConfiguration"/>.</param>
    /// <returns>
    /// The instance of <paramref name="other" /> which is referenced within the
    /// <paramref name="gameConfiguration" /> based on their equality.
    /// </returns>
    public static T? GetObjectOfConfig<T>(this GameConfiguration gameConfiguration, T? other)
        where T : class
    {
        if (other is null)
        {
            return null;
        }

        var result = gameConfiguration.GetObjectsOf<T>().FirstOrDefault(o => object.Equals(o, other));
        return result;
    }

    /// <summary>
    /// Gets the instance of <paramref name="other" /> which is referenced within
    /// the <paramref name="gameConfiguration" /> based on their equality.
    /// </summary>
    /// <param name="gameConfiguration">The game configuration.</param>
    /// <param name="other">The other instance of the same object, which may not
    /// be referenced by the <paramref name="gameConfiguration" />.</param>
    /// <returns>
    /// The instance of <paramref name="other" /> which is referenced within the
    /// <paramref name="gameConfiguration" /> based on their equality.
    /// </returns>
    public static object? GetObjectOfConfig(this GameConfiguration gameConfiguration, object? other)
    {
        if (other is null)
        {
            return null;
        }

        var result = gameConfiguration.GetObjectsOf(other.GetType().BaseType!).FirstOrDefault(o => object.Equals(o, other))
            ?? gameConfiguration.GetObjectsOf(other.GetType()).FirstOrDefault(o => object.Equals(o, other));
        return result;
    }

    private static IEnumerable<PowerUpDefinition> GetFurtherPowerUps(GameConfiguration gameConfiguration)
        => gameConfiguration.Maps.SelectMany(m => m.CharacterPowerUpDefinitions)
            .Concat(gameConfiguration.Skills.SelectMany(s => s.MasterDefinition?.PassivePowerUps ?? []));
}
