// <copyright file="ClientItemPricesUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.Interfaces;
using HNMO.Persistence.Initialization.Items;
using HNMO.PlugIns;

/// <summary>
/// This update gives the items, whose NPC price differed from the one which the clients show, the price of the clients:
/// seeds, spheres, seed spheres, the scrolls of the Rage Fighter, class quest items, and some event and shop items.
/// It also sets the drop levels of those scrolls and of the spheres 4 and 5. A value the host changed is kept.
/// </summary>
[PlugIn]
[Display(Name = PlugInName, Description = PlugInDescription)]
[Guid("C5D8A9E3-61B4-4F7E-8C20-7B9F3E1A6D58")]
public class ClientItemPricesUpdatePlugIn : UpdatePlugInBase
{
    /// <summary>The plug-in name.</summary>
    internal const string PlugInName = "NPC prices as the clients show them";

    /// <summary>The plug-in description.</summary>
    internal const string PlugInDescription = "Seeds, spheres, seed spheres, Rage Fighter scrolls, class quest items and some event items get the price the game shows, unless the host changed it.";

    /// <summary>Gets the scrolls with their old and new price and drop level.</summary>
    internal static IReadOnlyList<(short Number, int OldPrice, int Price, byte OldDropLevel, byte DropLevel)> Scrolls { get; } =
    [
        (30, 175_000, 100_000, 80, 70), // Chain Drive
        (31, 345_000, 175_000, 100, 80), // Dark Side
        (32, 265_000, 100_000, 90, 70), // Dragon Roar
        (33, 345_000, 265_000, 100, 90), // Dragon Slasher
        (34, 345_000, 175_000, 100, 80), // Ignore Defense
        (35, 265_000, 35_000, 90, 50), // Increase Health
        (36, 60_000, 25_000, 70, 40), // Increase Block
    ];

    /// <summary>Gets the fixed buying prices by item group and number; an NPC pays a third.</summary>
    public static IReadOnlyDictionary<(byte Group, short Number), int> FixedPrices { get; } = CreateFixedPrices();

    /// <inheritdoc />
    public override string Name => PlugInName;

    /// <inheritdoc />
    public override string Description => PlugInDescription;

    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 24, 13, 0, 0, DateTimeKind.Utc);

    /// <summary>Sets the prices and drop levels which still have their old value.</summary>
    /// <param name="context">The context.</param>
    /// <param name="gameConfiguration">The game configuration.</param>
    internal static void Apply(IContext context, GameConfiguration gameConfiguration)
    {
        // The formula of the invitation, "(level - 1) * 60000", gives a price below zero at level 0.
        if (Find(nameof(ItemPriceDefinitionNames.DevilsInvitation)) is { BasePriceFormula: "(level - 1) * 60000" } invitation
            && invitation.PricePerLevel.All(row => row.Level != 0))
        {
            var row = context.CreateNew<ItemLevelPrice>();
            row.Level = 0;
            row.Price = 60_000;
            invitation.PricePerLevel.Add(row);
        }

        if (Find(nameof(ItemPriceDefinitionNames.FixedValue)) is not { } fixedValue)
        {
            return;
        }

        var accessories = Find(nameof(ItemPriceDefinitionNames.Accessories));
        foreach (var item in gameConfiguration.Items)
        {
            if (item.Group == 15 && Scrolls.FirstOrDefault(s => s.Number == item.Number) is { Price: > 0 } scroll)
            {
                item.Value = item.Value == scroll.OldPrice ? scroll.Price : item.Value;
                item.DropLevel = item.DropLevel == scroll.OldDropLevel ? scroll.DropLevel : item.DropLevel;
                continue;
            }

            if (item is { Group: 12, Number: 73 or 74, DropLevel: 0 })
            {
                item.DropLevel = item.Number == 73 ? (byte)142 : (byte)152;
            }

            if (item.Value != 0 || (item.PriceDefinition is { } current && !Equals(current, accessories)))
            {
                continue; // the host gave it a price
            }

            if (item is { Group: 14, Number: 110 })
            {
                item.PriceDefinition = Find(nameof(ItemPriceDefinitionNames.ImperialGuardianItems)) ?? item.PriceDefinition;
            }
            else if (FixedPrices.TryGetValue((item.Group, item.Number), out var price))
            {
                item.Value = price;
                item.PriceDefinition = fixedValue;
            }
        }

        ItemPriceDefinition? Find(string resourceName)
        {
            var name = ItemPriceDefinitionNames.ResourceManager.GetLocalizedString(resourceName);
            return gameConfiguration.ItemPriceDefinitions.FirstOrDefault(d =>
                d.Name.SourceKey == name.SourceKey || d.Name.ValueInNeutralLanguage == name.ValueInNeutralLanguage);
        }
    }

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        Apply(context, gameConfiguration);
        return ValueTask.CompletedTask;
    }

    private static Dictionary<(byte Group, short Number), int> CreateFixedPrices()
    {
        var result = new Dictionary<(byte Group, short Number), int>
        {
            [(12, 70)] = 100_000, // Sphere (Mono)
            [(12, 71)] = 150_000, // Sphere (Di)
            [(12, 72)] = 200_000, // Sphere (Tri)
            [(12, 73)] = 250_000, // Sphere (4)
            [(12, 74)] = 300_000, // Sphere (5)
            [(13, 107)] = 15_700, // Lethal Wizard's Ring
            [(14, 111)] = 600_000, // Mirror of Dimensions
            [(14, 141)] = 672_000, // Shining Jewellery Case
            [(14, 142)] = 546_000, // Elegant Jewellery Case
            [(14, 143)] = 471_000, // Steel Jewellery Case
            [(14, 144)] = 363_000, // Old Jewellery Case
        };

        Add(500_000, 12, 60, 61, 62, 63, 64, 65); // seeds
        for (short level = 0; level < 5; level++)
        {
            for (short element = 0; element < 6; element++)
            {
                result[(12, (short)(100 + (level * 6) + element))] = 1_050_000 + (level * 75_000); // seed spheres
            }
        }

        Add(9_000, 14, 23, 24, 25, 26, 65, 66, 67, 68); // class quest items
        Add(3_000, 13, 64, 65, 76, 80, 109, 110, 111, 112, 113, 114, 115); // pets, rings and necklaces of the cash shop
        Add(6_000, 13, 122, 123); // skeleton ring and pet
        Add(3_000, 14, 112, 113, 121, 122, 123, 124); // keys and boxes
        return result;

        void Add(int price, byte group, params short[] numbers)
        {
            foreach (var number in numbers)
            {
                result[(group, number)] = price;
            }
        }
    }
}
