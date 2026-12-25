// <copyright file="SeasonNineMarketShopsUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates.SeasonNine;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Persistence.Initialization.Items;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Equips the six Season 9 Loren Market merchants (683–688: Marce, Silvia, Izabel, Sophia, Bolo, Christine)
/// with their Season 9 shops and places them on Loren Market (map 79) when running in Season 9 mode.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.SeasonNineMarketShopsUpdatePlugIn_Name), Description = nameof(PlugInResources.SeasonNineMarketShopsUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("C7D42E1B-9F3A-4D62-B81E-5A2F8C913D79")]
public class SeasonNineMarketShopsUpdatePlugIn : SeasonNineUpdatePlugInBase
{
    private const byte LorenMarketMapNumber = 79;

    private static readonly (short NpcNumber, short SpawnNumber, byte X, byte Y, bool IsRepairShop)[] MarketTargets =
    [
        (683, 100, 128, 121, false), // Marce
        (684, 101, 128, 133, false), // Silvia
        (685, 102, 139, 140, false), // Izabel
        (686, 103, 134, 127, true),  // Sophia (repair)
        (687, 104, 116, 115, true),  // Bolo (repair)
        (688, 105, 135, 112, false), // Christine
    ];

    private static readonly (byte Slot, byte Group, byte Number, byte Level, byte Durability)[] SdAndComplexEntries =
    [
        (0, 14, 35, 0, 1),  // Small SD Potion x1
        (1, 14, 36, 0, 1),  // Medium SD Potion x1
        (2, 14, 37, 0, 1),  // Large SD Potion x1
        (3, 14, 38, 0, 1),  // Small Complex Potion x1
        (4, 14, 39, 0, 1),  // Medium Complex Potion x1
        (5, 14, 40, 0, 1),  // Large Complex Potion x1
        (8, 14, 35, 0, 3),  // Small SD Potion x3
        (9, 14, 36, 0, 3),  // Medium SD Potion x3
        (10, 14, 37, 0, 3), // Large SD Potion x3
        (11, 14, 38, 0, 3), // Small Complex Potion x3
        (12, 14, 39, 0, 3), // Medium Complex Potion x3
        (13, 14, 40, 0, 3), // Large Complex Potion x3
    ];

    private static readonly (byte Slot, byte Group, byte Number, byte Level, byte Durability)[] RepairShopEntries =
    [
        (0, 14, 0, 0, 1),   // Apple +0 x1
        (1, 14, 1, 0, 1),   // Small Healing Potion +0 x1
        (2, 14, 2, 0, 1),   // Medium Healing Potion +0 x1
        (3, 14, 3, 0, 1),   // Large Healing Potion +0 x1
        (4, 14, 4, 0, 1),   // Small Mana Potion +0 x1
        (5, 14, 5, 0, 1),   // Medium Mana Potion +0 x1
        (6, 14, 6, 0, 1),   // Large Mana Potion +0 x1
        (7, 14, 8, 0, 1),   // Antidote +0 x1
        (8, 14, 0, 0, 3),   // Apple +0 x3
        (9, 14, 1, 0, 3),   // Small Healing Potion +0 x3
        (10, 14, 2, 0, 3),  // Medium Healing Potion +0 x3
        (11, 14, 3, 0, 3),  // Large Healing Potion +0 x3
        (12, 14, 4, 0, 3),  // Small Mana Potion +0 x3
        (13, 14, 5, 0, 3),  // Medium Mana Potion +0 x3
        (14, 14, 6, 0, 3),  // Large Mana Potion +0 x3
        (15, 14, 8, 0, 3),  // Antidote +0 x3
        (16, 14, 0, 1, 1),  // Apple +1 x1
        (17, 14, 1, 1, 1),  // Small Healing Potion +1 x1
        (18, 14, 2, 1, 1),  // Medium Healing Potion +1 x1
        (19, 14, 3, 1, 1),  // Large Healing Potion +1 x1
        (20, 14, 0, 1, 3),  // Apple +1 x3
        (21, 14, 1, 1, 3),  // Small Healing Potion +1 x3
        (22, 14, 2, 1, 3),  // Medium Healing Potion +1 x3
        (23, 14, 3, 1, 3),  // Large Healing Potion +1 x3
        (24, 4, 7, 0, 255), // Bolt +0
        (25, 4, 7, 1, 255), // Bolt +1
        (26, 4, 7, 2, 255), // Bolt +2
        (27, 4, 7, 3, 255), // Bolt +3
        (28, 4, 15, 0, 255), // Arrows +0
        (29, 4, 15, 1, 255), // Arrows +1
        (30, 4, 15, 2, 255), // Arrows +2
        (31, 4, 15, 3, 255), // Arrows +3
    ];

    /// <summary>
    /// Initializes a new instance of the <see cref="SeasonNineMarketShopsUpdatePlugIn"/> class.
    /// </summary>
    public SeasonNineMarketShopsUpdatePlugIn()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="SeasonNineMarketShopsUpdatePlugIn"/> class with an explicit season check.
    /// </summary>
    /// <param name="isSeasonNine">Returns <c>true</c> when running in Season 9 mode.</param>
    internal SeasonNineMarketShopsUpdatePlugIn(Func<bool> isSeasonNine)
        : base(isSeasonNine)
    {
    }

    /// <inheritdoc />
    public override string Name => PlugInResources.SeasonNineMarketShopsUpdatePlugIn_Name;

    /// <inheritdoc />
    public override string Description => PlugInResources.SeasonNineMarketShopsUpdatePlugIn_Description;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 25, 4, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    public override IEnumerable<UpdateDependency> DependsOn =>
    [
        typeof(SeasonNineMonstersUpdatePlugIn).GUID,
    ];

    /// <inheritdoc />
    protected override ValueTask ApplySeasonNineAsync(IContext context, GameConfiguration gameConfiguration)
    {
        var lorenMarket = gameConfiguration.Maps.FirstOrDefault(m => m.Number == LorenMarketMapNumber);
        foreach (var (npcNumber, spawnNumber, x, y, isRepairShop) in MarketTargets)
        {
            if (gameConfiguration.Monsters.FirstOrDefault(m => m.Number == npcNumber) is not { } merchant)
            {
                continue;
            }

            if (merchant.MerchantStore is null)
            {
                merchant.NpcWindow = NpcWindow.Merchant;
                merchant.MerchantStore = BuildStorage(
                    context,
                    gameConfiguration,
                    npcNumber,
                    isRepairShop ? RepairShopEntries : SdAndComplexEntries);
            }

            if (lorenMarket is not null
                && !gameConfiguration.Maps.Any(m => m.MonsterSpawns.Any(s => s.MonsterDefinition?.Number == npcNumber)))
            {
                var spawn = context.CreateNew<MonsterSpawnArea>();
                spawn.SetGuid(LorenMarketMapNumber, spawnNumber);
                spawn.GameMap = lorenMarket;
                spawn.MonsterDefinition = merchant;
                spawn.Quantity = 1;
                spawn.Direction = Direction.SouthWest;
                spawn.SpawnTrigger = SpawnTrigger.Automatic;
                spawn.X1 = x;
                spawn.X2 = x;
                spawn.Y1 = y;
                spawn.Y2 = y;
                lorenMarket.MonsterSpawns.Add(spawn);
            }
        }

        return ValueTask.CompletedTask;
    }

    private static ItemStorage BuildStorage(
        IContext context,
        GameConfiguration gameConfiguration,
        short npcNumber,
        (byte Slot, byte Group, byte Number, byte Level, byte Durability)[] entries)
    {
        var storage = context.CreateNew<ItemStorage>();
        storage.SetGuid(npcNumber);
        var helper = new ItemHelper(context, gameConfiguration);
        foreach (var (slot, group, number, level, durability) in entries)
        {
            if (!gameConfiguration.Items.Any(def => def.Group == group && def.Number == number))
            {
                continue;
            }

            var item = helper.CreateItem(slot, number, group, durability, level);
            storage.Items.Add(item);
        }

        return storage;
    }
}
