// <copyright file="GameConfigurationHelper.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel;

using System.Collections;
using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Attributes;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Configuration.Quests;
using HNMO.DataModel.Entities;

/// <summary>
/// Extensions to find objects in a configuration.
/// </summary>
public static class GameConfigurationHelper
{
    /// <summary>
    /// The functions which list all objects of a type.
    /// </summary>
    public static readonly IReadOnlyDictionary<Type, Func<GameConfiguration, IEnumerable>> Enumerables = new Dictionary<Type, Func<GameConfiguration, IEnumerable>>
    {
        [typeof(GameConfiguration)] = x => new[] { x },
        [typeof(ItemDefinition)] = x => x.Items,
        [typeof(ItemOptionDefinition)] = x => x.ItemOptions,
        [typeof(IncreasableItemOption)] = x => x.ItemOptions.SelectMany(o => o.PossibleOptions),
        [typeof(ItemSetGroup)] = x => x.ItemSetGroups,
        [typeof(ItemOfItemSet)] = x => x.ItemSetGroups.SelectMany(s => s.Items),
        [typeof(ItemLevelBonusTable)] = x => x.ItemLevelBonusTables,
        [typeof(LevelBonus)] = x => x.ItemLevelBonusTables.SelectMany(t => t.BonusPerLevel),
        [typeof(WeightedValueTable)] = x => x.WeightedValueTables,
        [typeof(WeightedValue)] = x => x.WeightedValueTables.SelectMany(t => t.Values),
        [typeof(ItemStatProfile)] = x => x.ItemStatProfiles,
        [typeof(ItemStatTerms)] = x => x.ItemStatProfiles.SelectMany(p => p.StatTerms),
        [typeof(ItemRequirementFormula)] = x => x.ItemStatProfiles.SelectMany(p => p.RequirementFormulas),
        [typeof(ItemPriceDefinition)] = x => x.ItemPriceDefinitions,
        [typeof(ItemLevelPrice)] = x => x.ItemPriceDefinitions.SelectMany(p => p.PricePerLevel),
        [typeof(ItemOptionCombinationBonus)] = x => x.ItemOptionCombinationBonuses,
        [typeof(CombinationBonusRequirement)] = x => x.ItemOptionCombinationBonuses.SelectMany(b => b.Requirements),
        [typeof(PowerUpDefinition)] = x => x.ItemOptionCombinationBonuses.Select(b => b.Bonus)
            .Concat(x.ItemOptions.SelectMany(o => o.PossibleOptions).Select(o => o.PowerUpDefinition))
            .Concat(x.ItemOptions.SelectMany(o => o.PossibleOptions).SelectMany(o => o.LevelDependentOptions).Select(l => l.PowerUpDefinition))
            .Concat(x.MagicEffects.SelectMany(e => e.PowerUpDefinitions))
            .Concat(x.MagicEffects.SelectMany(e => e.PowerUpDefinitionsPvp))
            .OfType<PowerUpDefinition>(),
        [typeof(ItemBasePowerUpDefinition)] = x => x.Items.SelectMany(i => i.BasePowerUpAttributes),
        [typeof(ItemDropItemGroup)] = x => x.Items.SelectMany(i => i.DropItems),
        [typeof(ItemOptionType)] = x => x.ItemOptionTypes,
        [typeof(ItemSlotType)] = x => x.ItemSlotTypes,
        [typeof(AttributeDefinition)] = x => x.Attributes,
        [typeof(StatAttributeDefinition)] = x => x.CharacterClasses.SelectMany(c => c.StatAttributes),
        [typeof(AttributeRelationship)] = x => x.CharacterClasses.SelectMany(c => c.AttributeCombinations)
            .Concat(x.GetObjectsOf<PowerUpDefinitionValue>().SelectMany(v => v.RelatedValues))
            .Concat(x.GlobalAttributeCombinations),
        [typeof(ConstValueAttribute)] = x => x.CharacterClasses.SelectMany(c => c.BaseAttributeValues).Concat(x.GlobalBaseAttributeValues),
        [typeof(SkillComboDefinition)] = x => x.CharacterClasses.Select(c => c.ComboDefinition).OfType<SkillComboDefinition>(),
        [typeof(SkillComboStep)] = x => x.GetObjectsOf<SkillComboDefinition>().SelectMany(c => c.Steps),
        [typeof(DropItemGroup)] = x => x.DropItemGroups,
        [typeof(CharacterClass)] = x => x.CharacterClasses,
        [typeof(JewelMix)] = x => x.JewelMixes,
        [typeof(MagicEffectDefinition)] = x => x.MagicEffects,
        [typeof(PowerUpDefinitionValue)] = x => x.MagicEffects.Select(e => e.Duration)
            .Concat(x.MagicEffects.Select(e => e.DurationPvp))
            .Concat(x.MagicEffects.Select(e => e.Chance))
            .Concat(x.MagicEffects.Select(e => e.ChancePvp))
            .Concat(x.GetObjectsOf<PowerUpDefinition>().Select(p => p.Boost))
            .OfType<PowerUpDefinitionValue>(),
        [typeof(SimpleElement)] = x => x.GetObjectsOf<PowerUpDefinitionValue>().Select(v => v.ConstantValue).OfType<SimpleElement>(),
        [typeof(MasterSkillRoot)] = x => x.MasterSkillRoots,
        [typeof(PlugInConfiguration)] = x => x.PlugInConfigurations,
        [typeof(GameMapDefinition)] = x => x.Maps,
        [typeof(ExitGate)] = x => x.Maps.SelectMany(m => m.ExitGates),
        [typeof(EnterGate)] = x => x.Maps.SelectMany(m => m.EnterGates),
        [typeof(BattleZoneDefinition)] = x => x.Maps.Select(m => m.BattleZone).OfType<BattleZoneDefinition>(),
        [typeof(GameMapTerrainVariant)] = x => x.Maps.SelectMany(m => m.TerrainVariants),
        [typeof(MonsterSpawnArea)] = x => x.Maps.SelectMany(m => m.MonsterSpawns)
            .Concat(x.MiniGameDefinitions.SelectMany(g => g.ChangeEvents).Select(e => e.SpawnArea).OfType<MonsterSpawnArea>()),
        [typeof(AttributeRequirement)] = x => x.Maps.SelectMany(m => m.MapRequirements)
            .Concat(x.Items.SelectMany(i => i.Requirements))
            .Concat(x.Skills.SelectMany(s => s.Requirements))
            .Concat(x.Skills.SelectMany(s => s.ConsumeRequirements)),
        [typeof(MonsterDefinition)] = x => x.Monsters,
        [typeof(ItemStorage)] = x => x.Monsters.Select(m => m.MerchantStore).OfType<ItemStorage>(),
        [typeof(Configuration.ItemCrafting.ItemCrafting)] = x => x.Monsters.SelectMany(m => m.ItemCraftings),
        [typeof(MonsterAttribute)] = x => x.Monsters.SelectMany(m => m.Attributes),
        [typeof(QuestDefinition)] = x => x.Monsters.SelectMany(m => m.Quests),
        [typeof(Skill)] = x => x.Skills,
        [typeof(WarpInfo)] = x => x.WarpList,
        [typeof(MiniGameDefinition)] = x => x.MiniGameDefinitions,
        [typeof(MiniGameReward)] = x => x.MiniGameDefinitions.SelectMany(g => g.Rewards),
        [typeof(MiniGameSpawnWave)] = x => x.MiniGameDefinitions.SelectMany(g => g.SpawnWaves),
        [typeof(MiniGameChangeEvent)] = x => x.MiniGameDefinitions.SelectMany(g => g.ChangeEvents),
        [typeof(MiniGameTerrainChange)] = x => x.MiniGameDefinitions.SelectMany(g => g.ChangeEvents).SelectMany(e => e.TerrainChanges),
    };

    /// <summary>Gets all objects of a type.</summary>
    /// <typeparam name="T">The type. Only this exact type is looked up.</typeparam>
    /// <param name="gameConfiguration">The configuration.</param>
    /// <returns>The objects. There are none if the type is not in <see cref="Enumerables"/>.</returns>
    public static IEnumerable<T> GetObjectsOf<T>(this GameConfiguration gameConfiguration)
    {
        return gameConfiguration.GetObjectsOf(typeof(T)).Cast<T>();
    }

    /// <summary>Gets all objects of a type.</summary>
    /// <param name="gameConfiguration">The configuration.</param>
    /// <param name="type">The type. Only this exact type is looked up.</param>
    /// <returns>The objects. There are none if the type is not in <see cref="Enumerables"/>.</returns>
    public static IEnumerable<object> GetObjectsOf(this GameConfiguration gameConfiguration, Type type)
    {
        return Enumerables.TryGetValue(type, out var objects) ? objects(gameConfiguration).Cast<object>() : [];
    }

    /// <summary>Finds the object of the configuration which is equal to another object.</summary>
    /// <typeparam name="T">The type of the objects.</typeparam>
    /// <param name="gameConfiguration">The configuration.</param>
    /// <param name="other">The other object.</param>
    /// <returns>The first equal object, or <c>null</c> if there is none.</returns>
    public static T? GetObjectOfConfig<T>(this GameConfiguration gameConfiguration, T? other)
        where T : class
    {
        return other is null ? null : gameConfiguration.GetObjectsOf<T>().FirstOrDefault(x => Equals(x, other));
    }

    /// <summary>Finds the object of the configuration which is equal to another object.</summary>
    /// <param name="gameConfiguration">The configuration.</param>
    /// <param name="other">The other object. Objects of its base type are searched before those of its own type.</param>
    /// <returns>The first equal object, or <c>null</c> if there is none.</returns>
    /// <exception cref="NullReferenceException">The type of the other object is <see cref="object"/>, which has no base type.</exception>
    public static object? GetObjectOfConfig(this GameConfiguration gameConfiguration, object? other)
    {
        if (other is null)
        {
            return null;
        }

        var type = other.GetType();
        var baseType = type.BaseType ?? throw new NullReferenceException();
        return gameConfiguration.GetObjectsOf(baseType).Concat(gameConfiguration.GetObjectsOf(type)).FirstOrDefault(x => Equals(x, other));
    }
}
