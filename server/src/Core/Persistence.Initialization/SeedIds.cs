// <copyright file="SeedIds.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization;

using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Attributes;
using HNMO.DataModel.Composition;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Configuration.Quests;
using HNMO.DataModel.Entities;

/// <summary>Makes the fixed identifiers of the default data. Databases of hosts refer to them, so they never change.</summary>
public static class SeedIds
{
    private static readonly Dictionary<Type, int> Numbers = new()
    {
        [typeof(GameConfiguration)] = 0x0001,
        [typeof(GameClientDefinition)] = 0x0002,
        [typeof(GameServerDefinition)] = 0x0003,
        [typeof(GameServerConfiguration)] = 0x0004,
        [typeof(GameServerEndpoint)] = 0x0005,
        [typeof(ConnectServerDefinition)] = 0x0006,
        [typeof(ChatServerDefinition)] = 0x0008,
        [typeof(ChatServerEndpoint)] = 0x0009,
        [typeof(SystemConfiguration)] = 0x0010,
        [typeof(AttributeDefinition)] = 0x0020,
        [typeof(AttributeRelationship)] = 0x0021,
        [typeof(AttributeRequirement)] = 0x0022,
        [typeof(ConstValueAttribute)] = 0x0023,
        [typeof(PowerUpDefinition)] = 0x0024,
        [typeof(PowerUpDefinitionValue)] = 0x0025,
        [typeof(CharacterClass)] = 0x0040,
        [typeof(StatAttributeDefinition)] = 0x0041,
        [typeof(ItemDefinition)] = 0x0080,
        [typeof(ItemOption)] = 0x0081,
        [typeof(ItemOptionCombinationBonus)] = 0x0082,
        [typeof(ItemOptionDefinition)] = 0x0083,
        [typeof(ItemOptionOfLevel)] = 0x0084,
        [typeof(ItemOptionType)] = 0x0085,
        [typeof(ItemSlotType)] = 0x0086,
        [typeof(CombinationBonusRequirement)] = 0x0087,
        [typeof(IncreasableItemOption)] = 0x0088,
        [typeof(ItemBasePowerUpDefinition)] = 0x0089,
        [typeof(ItemLevelBonusTable)] = 0x0090,
        [typeof(LevelBonus)] = 0x0091,
        [typeof(ItemSetGroup)] = 0x0092,
        [typeof(ItemOfItemSet)] = 0x0093,
        [typeof(ItemPriceDefinition)] = 0x0094,
        [typeof(ItemLevelPrice)] = 0x0095,
        [typeof(ItemCrafting)] = 0x0100,
        [typeof(ItemCraftingRequiredItem)] = 0x0101,
        [typeof(ItemCraftingResultItem)] = 0x0102,
        [typeof(SimpleCraftingSettings)] = 0x0103,
        [typeof(JewelMix)] = 0x0104,
        [typeof(DropItemGroup)] = 0x0200,
        [typeof(ItemDropItemGroup)] = 0x0201,
        [typeof(GameMapDefinition)] = 0x0300,
        [typeof(EnterGate)] = 0x0301,
        [typeof(ExitGate)] = 0x0302,
        [typeof(BattleZoneDefinition)] = 0x0310,
        [typeof(WarpInfo)] = 0x0320,
        [typeof(Skill)] = 0x0400,
        [typeof(SkillComboDefinition)] = 0x0401,
        [typeof(SkillComboStep)] = 0x0402,
        [typeof(MagicEffectDefinition)] = 0x0410,
        [typeof(MasterSkillDefinition)] = 0x0420,
        [typeof(MasterSkillRoot)] = 0x0421,
        [typeof(MiniGameDefinition)] = 0x0500,
        [typeof(MiniGameChangeEvent)] = 0x0501,
        [typeof(MiniGameReward)] = 0x0502,
        [typeof(MiniGameSpawnWave)] = 0x0503,
        [typeof(MiniGameTerrainChange)] = 0x0504,
        [typeof(Rectangle)] = 0x0505,
        [typeof(MonsterDefinition)] = 0x0600,
        [typeof(MonsterAttribute)] = 0x0601,
        [typeof(MonsterSpawnArea)] = 0x0602,
        [typeof(QuestDefinition)] = 0x0700,
        [typeof(QuestItemRequirement)] = 0x0701,
        [typeof(QuestMonsterKillRequirement)] = 0x0702,
        [typeof(QuestReward)] = 0x0703,
        [typeof(PlugInConfiguration)] = 0x0800,
        [typeof(ItemStorage)] = 0x1000,
        [typeof(Item)] = 0x1001,
    };

    /// <summary>Gets the kinds of objects which have fixed identifiers, with their numbers.</summary>
    public static IReadOnlyDictionary<Type, int> KnownTypes => Numbers;

    /// <summary>Makes an identifier.</summary>
    /// <typeparam name="T">The kind of the object.</typeparam>
    /// <param name="number">The number of the object, or of what it belongs to.</param>
    /// <param name="second">The number below that.</param>
    /// <param name="third">The number below that.</param>
    /// <returns>The identifier.</returns>
    /// <exception cref="InvalidOperationException">This kind of object has no fixed identifiers. A random one would be a new one each time.</exception>
    public static Guid Create<T>(short number, short second = 0, byte third = 0) => Create(typeof(T), number, second, third);

    /// <summary>Makes an identifier.</summary>
    /// <param name="type">The kind of the object. Stored classes count as what they are made from.</param>
    /// <param name="number">The number of the object, or of what it belongs to.</param>
    /// <param name="second">The number below that.</param>
    /// <param name="third">The number below that.</param>
    /// <returns>The identifier.</returns>
    /// <exception cref="InvalidOperationException">This kind of object has no fixed identifiers. A random one would be a new one each time.</exception>
    public static Guid Create(Type type, short number, short second = 0, byte third = 0)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            if (Numbers.TryGetValue(current, out var typeNumber))
            {
                return new(typeNumber, number, second, third, 0, 0, 0, 0, 0, 0, 0);
            }
        }

        throw new InvalidOperationException($"The type {type} has no fixed identifiers.");
    }

    /// <summary>Gets the number of a kind of item in one value.</summary>
    /// <param name="group">The group.</param>
    /// <param name="number">The number.</param>
    /// <returns>The value. It's negative from group 8 on.</returns>
    public static short PackItem(byte group, short number) => unchecked((short)((group * 4096) | (ushort)number));

    /// <summary>Gets the number of a map in one value.</summary>
    /// <param name="number">The number.</param>
    /// <param name="discriminator">Tells maps with the same number apart.</param>
    /// <returns>The value.</returns>
    public static short PackMap(short number, int discriminator) => unchecked((short)((discriminator * 256) | (ushort)number));
}
