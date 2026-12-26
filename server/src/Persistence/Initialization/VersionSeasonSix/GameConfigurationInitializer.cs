// <copyright file="GameConfigurationInitializer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.VersionSeasonSix;

using System.Reflection;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Attributes;
using HNMO.Persistence.Initialization.CharacterClasses;
using HNMO.Persistence.Initialization.Items;
using HNMO.Persistence.Initialization.VersionSeasonSix.Events;
using HNMO.Persistence.Initialization.VersionSeasonSix.Items;

/// <summary>
/// Initializes the <see cref="GameConfiguration"/>.
/// </summary>
public class GameConfigurationInitializer : GameConfigurationInitializerBase
{
    /// <summary>
    /// The maximum level of the additional option (<see cref="ItemOptionTypes.Option"/>): the Jewel of Life raises it
    /// up to +28 (level 7), like the Season 6/9 server suites do. Drops keep their own maximum
    /// (<see cref="GameConfiguration.MaximumItemOptionLevelDrop"/>).
    /// </summary>
    internal const int MaximumAdditionalOptionLevel = 7;

    /// <summary>
    /// Initializes a new instance of the <see cref="GameConfigurationInitializer"/> class.
    /// </summary>
    /// <param name="context">The context.</param>
    /// <param name="gameConfiguration">The game configuration.</param>
    public GameConfigurationInitializer(IContext context, GameConfiguration gameConfiguration)
        : base(context, gameConfiguration)
    {
    }

    /// <inheritdoc />
    protected override IEnumerable<ItemOptionType> OptionTypes
    {
        get
        {
            // we take all in season 6
            return typeof(ItemOptionTypes)
                .GetProperties(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Where(p => p.PropertyType == typeof(ItemOptionType))
                .Select(p => p.GetValue(typeof(ItemOptionType)))
                .OfType<ItemOptionType>()
                .ToList();
        }
    }

    /// <inheritdoc />
    protected override int MaximumOptionLevel => MaximumAdditionalOptionLevel;

    /// <summary>Gets whether character classes should be configured with classic PvP (no SD shield).</summary>
    protected virtual bool UseClassicPvp => false;

    /// <summary>
    /// Creates the initializer of the event tickets and their ingredients.
    /// </summary>
    /// <returns>The initializer.</returns>
    private protected virtual EventTicketItems CreateEventTicketItems() => new(this.Context, this.GameConfiguration);

    /// <inheritdoc />
    public override void Initialize()
    {
        base.Initialize();

        this.GameConfiguration.ItemOptions.Add(this.CreateOptionDefinition(Stats.BaseDamageBonus, ItemOptionDefinitionNumbers.PhysicalAndWizardryAttack));
        this.GameConfiguration.ItemOptions.Add(this.CreateOptionDefinition(Stats.CurseBaseDmg, ItemOptionDefinitionNumbers.CurseAttack));

        var maximumAllianceSizeDef = Stats.MaximumAllianceSize.GetPersistent(this.GameConfiguration);
        var maximumAllianceSizeValue = this.Context.CreateNew<ConstValueAttribute>(5f, maximumAllianceSizeDef, AggregateType.AddRaw);
        this.GameConfiguration.GlobalBaseAttributeValues.Add(maximumAllianceSizeValue);

        new CharacterClassInitialization(this.Context, this.GameConfiguration, this.UseClassicPvp).Initialize();
        new SkillsInitializer(this.Context, this.GameConfiguration).Initialize();
        new Orbs(this.Context, this.GameConfiguration).Initialize();
        new Scrolls(this.Context, this.GameConfiguration).Initialize();
        this.CreateEventTicketItems().Initialize();
        new Wings(this.Context, this.GameConfiguration).Initialize();
        new Pets(this.Context, this.GameConfiguration).Initialize();
        new ExcellentOptions(this.Context, this.GameConfiguration).Initialize();
        new HarmonyOptions(this.Context, this.GameConfiguration).Initialize();
        new GuardianOptions(this.Context, this.GameConfiguration).Initialize();
        new Armors(this.Context, this.GameConfiguration).Initialize();
        new LuckyItems(this.Context, this.GameConfiguration).Initialize();
        new Weapons(this.Context, this.GameConfiguration).Initialize();
        new Potions(this.Context, this.GameConfiguration).Initialize();
        new Jewels(this.Context, this.GameConfiguration).Initialize();
        new Misc(this.Context, this.GameConfiguration).Initialize();
        new PackedJewels(this.Context, this.GameConfiguration).Initialize();
        new Jewelery(this.Context, this.GameConfiguration).Initialize();
        new AncientSets(this.Context, this.GameConfiguration).Initialize();
        new BoxOfLuck(this.Context, this.GameConfiguration).Initialize();
        new GensRewardItems(this.Context, this.GameConfiguration).Initialize();
        new GoblinBoxItems(this.Context, this.GameConfiguration).Initialize();
        new ChaosCardItems(this.Context, this.GameConfiguration).Initialize();
        this.CreateJewelMixes();
        new NpcInitialization(this.Context, this.GameConfiguration).Initialize();
        new InvasionMobsInitialization(this.Context, this.GameConfiguration).Initialize();
        new GameMapsInitializer(this.Context, this.GameConfiguration).Initialize();

        // The jewels drop by monster level (monster item drop rate table of the Season 6/9 server suites).
        Updates.JewelDropsByMonsterLevelUpdatePlugIn.Apply(this.Context, this.GameConfiguration);
        this.AssignCharacterClassHomeMaps();
        this.WireRenaDropToEventMaps();
        new SocketSystem(this.Context, this.GameConfiguration).Initialize();
        new ChaosMixes(this.Context, this.GameConfiguration).Initialize();
        new CraftingTalismans(this.Context, this.GameConfiguration).Initialize();
        new Gates(this.Context, this.GameConfiguration).Initialize();
        new Quest(this.Context, this.GameConfiguration).Initialize();
        new Quests(this.Context, this.GameConfiguration).Initialize();

        // The HNMO skills; their trial quests need the monsters, the items and the elf soldier.
        new Skills.HnmoSkillsInitializer(this.Context, this.GameConfiguration).Initialize();
        new Skills.HnmoTrialQuestsInitializer(this.Context, this.GameConfiguration).Initialize();
        new HnmoArenaHeraldInitializer(this.Context, this.GameConfiguration).Initialize();
        new DevilSquareInitializer(this.Context, this.GameConfiguration).Initialize();
        new BloodCastleInitializer(this.Context, this.GameConfiguration).Initialize();
        new ChaosCastleInitializer(this.Context, this.GameConfiguration).Initialize();
        new CastleSiegeInitializer(this.Context, this.GameConfiguration).Initialize();
        new KanturuInitializer(this.Context, this.GameConfiguration).Initialize();
        new DoppelgangerInitializer(this.Context, this.GameConfiguration).Initialize();
        new IllusionTempleInitializer(this.Context, this.GameConfiguration).Initialize();
        new ImperialGuardianInitializer(this.Context, this.GameConfiguration).Initialize();
        new CrywolfInitializer(this.Context, this.GameConfiguration).Initialize();
        EventTicketItems.AssignFreeTicketItems(this.GameConfiguration);
        new CashShopItems(this.Context, this.GameConfiguration).Initialize();
        new BuffItems(this.Context, this.GameConfiguration).Initialize();
        new CashShopCharmItems(this.Context, this.GameConfiguration).Initialize();

        // After all items exist.
        new ItemRules(this.Context, this.GameConfiguration).Initialize();
        new CashShopInitializer(this.Context, this.GameConfiguration).Initialize();
        new ItemPriceDefinitions(this.Context, this.GameConfiguration).Initialize();
        Updates.ClientItemPricesUpdatePlugIn.Apply(this.Context, this.GameConfiguration);
        Updates.SocketItemDropsUpdatePlugIn.Apply(this.Context, this.GameConfiguration);
    }

    /// <summary>
    /// Wires the Rena <see cref="DropItemGroup"/> (created in <see cref="Misc"/>) to the Blood Castle
    /// and Devil Square 5-7 event maps, so it only drops there instead of everywhere.
    /// </summary>
    private void WireRenaDropToEventMaps()
    {
        var renaDropGroup = this.GameConfiguration.DropItemGroups
            .FirstOrDefault(g => g.PossibleItems.Any(i => i.Group == 14 && i.Number == 21));
        if (renaDropGroup is null)
        {
            return;
        }

        var eventMaps = this.GameConfiguration.Maps
            .Where(m => m.Name.Value?.StartsWith("Blood Castle") is true || m.Name.Value is "Devil Square 5" or "Devil Square 6" or "Devil Square 7");
        foreach (var map in eventMaps)
        {
            if (!map.DropItemGroups.Contains(renaDropGroup))
            {
                map.DropItemGroups.Add(renaDropGroup);
            }
        }
    }

    private void CreateJewelMixes()
    {
        this.CreateJewelMix(0, 13, 0xE, 30); // Bless
        this.CreateJewelMix(1, 14, 0xE, 31); // Soul
        this.CreateJewelMix(2, 16, 0xE, 136); // Jewel of Life
        this.CreateJewelMix(3, 22, 0xE, 137); // Jewel of Creation
        this.CreateJewelMix(4, 31, 0xE, 138); // Jewel of Guardian
        this.CreateJewelMix(5, 41, 0xE, 139); // Gemstone
        this.CreateJewelMix(6, 42, 0xE, 140); // Jewel of Harmony
        this.CreateJewelMix(7, 15, 0xC, 141); // Chaos
        this.CreateJewelMix(8, 43, 0xE, 142); // Lower Refine Stone
        this.CreateJewelMix(9, 44, 0xE, 143); // Higher Refine Stone
    }

    private void CreateJewelMix(byte mixNumber, int itemNumber, int itemGroup, int packedJewelId)
    {
        var singleJewel = this.GameConfiguration.Items.First(i => i.Group == itemGroup && i.Number == itemNumber);
        var packedJewel = this.GameConfiguration.Items.First(i => i.Group == 0x0C && i.Number == packedJewelId);
        var jewelMix = this.Context.CreateNew<JewelMix>();
        jewelMix.SetGuid(mixNumber);
        jewelMix.Number = mixNumber;
        jewelMix.SingleJewel = singleJewel;
        jewelMix.MixedJewel = packedJewel;
        this.GameConfiguration.JewelMixes.Add(jewelMix);
    }
}
