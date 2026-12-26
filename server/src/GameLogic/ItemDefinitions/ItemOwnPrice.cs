// <copyright file="ItemOwnPrice.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.ItemDefinitions;

using System.Globalization;
using System.Text.RegularExpressions;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.Interfaces;
using HNMO.Persistence;

/// <summary>
/// The buying price which a host gives a single item. It's the price of one piece at +0 without options.
/// </summary>
/// <remarks>
/// The item gets a price definition of its own, which scales the former price. So the price still grows with the item
/// level, the options and the number of pieces as before, and other items which shared the former definition keep theirs.
/// </remarks>
public static partial class ItemOwnPrice
{
    private const string AutomaticPriceFormula = "automaticPrice";

    private const long MaximumPrice = 2_000_000_000;

    private static readonly ItemPriceCalculator Calculator = new();

    /// <summary>
    /// Gets the price which a player pays for one piece at +0 without options.
    /// </summary>
    /// <param name="definition">The item definition.</param>
    /// <returns>The price; 0, if the formula of the item can't be evaluated.</returns>
    public static int Get(ItemDefinition definition)
    {
        try
        {
            return (int)Math.Clamp(Calculator.CalculateFinalBuyingPrice(CreatePiece(definition)), 0, MaximumPrice);
        }
        catch (InvalidOperationException)
        {
            // One wrong formula of a host must not keep the whole page from opening.
            return 0;
        }
    }

    /// <summary>
    /// Determines whether the item has a price which was set by <see cref="Set"/>.
    /// </summary>
    /// <param name="definition">The item definition.</param>
    /// <returns><c>True</c>, if the item has its own price.</returns>
    public static bool HasOwnPrice(ItemDefinition definition)
        => definition.PriceDefinition?.BasePriceFormula is { } formula && OwnFormula().IsMatch(formula);

    /// <summary>
    /// Sets the price of one piece at +0 without options.
    /// </summary>
    /// <param name="definition">The item definition.</param>
    /// <param name="price">The price, at least 1.</param>
    /// <param name="gameConfiguration">The game configuration.</param>
    /// <param name="context">The context which creates the price definition.</param>
    public static void Set(ItemDefinition definition, int price, GameConfiguration gameConfiguration, IContext context)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(price, 1);

        var former = definition.PriceDefinition;
        var current = GetUnrounded(definition);
        var match = OwnFormula().Match(former?.BasePriceFormula ?? string.Empty);
        var baseFormula = string.IsNullOrWhiteSpace(former?.BasePriceFormula) ? AutomaticPriceFormula : former.BasePriceFormula;
        long divisor = current;
        if (match.Success)
        {
            // The price was set before: scale the original formula anew, instead of nesting it deeper with each change.
            baseFormula = match.Groups["formula"].Value;
            var formerPrice = long.Parse(match.Groups["price"].Value, CultureInfo.InvariantCulture);
            var formerDivisor = long.Parse(match.Groups["divisor"].Value, CultureInfo.InvariantCulture);
            divisor = Math.Max(1, (long)Math.Round((decimal)current * formerDivisor / formerPrice));
        }

        if (current <= 0)
        {
            // There is nothing to scale, so the item costs the same at every level.
            baseFormula = "1";
            divisor = 1;
        }

        var isShared = former is not null && gameConfiguration.Items.Any(item => item != definition && item.PriceDefinition == former);
        var own = former;
        if (own is null || isShared || !match.Success)
        {
            own = context.CreateNew<ItemPriceDefinition>();
            own.Name = new LocalizedString($"{definition.Name.ValueInNeutralLanguage} ({definition.Group}, {definition.Number})");
            own.Modifiers = former?.Modifiers ?? ItemPriceModifiers.All;
            own.QuantityScaling = former?.QuantityScaling ?? ItemPriceQuantityScaling.None;
            own.SellingPriceRounding = former?.SellingPriceRounding ?? ItemPriceRounding.Default;
            own.CraftingReferencePrice = former?.CraftingReferencePrice;
            foreach (var row in former?.PricePerLevel ?? [])
            {
                var ownRow = context.CreateNew<ItemLevelPrice>();
                ownRow.Level = row.Level;
                ownRow.Price = row.Price;
                own.PricePerLevel.Add(ownRow);
            }

            gameConfiguration.ItemPriceDefinitions.Add(own);
            definition.PriceDefinition = own;
        }

        foreach (var row in own.PricePerLevel)
        {
            row.Price = current > 0 ? (long)Math.Clamp(Math.Round((decimal)row.Price * price / current), 0, MaximumPrice) : price;
        }

        own.BasePriceFormula = string.Create(CultureInfo.InvariantCulture, $"floor(({baseFormula}) * {price} / {divisor})");
    }

    private static long GetUnrounded(ItemDefinition definition)
    {
        try
        {
            return ItemPriceCalculator.CalculateBuyingPrice(CreatePiece(definition));
        }
        catch (InvalidOperationException)
        {
            return 0;
        }
    }

    private static TemporaryItem CreatePiece(ItemDefinition definition)
    {
        // The full durability is one piece of equipment and a full bundle of arrows, but a whole stack of potions.
        var isPiece = definition.PriceDefinition?.QuantityScaling == ItemPriceQuantityScaling.PerPiece || definition.Durability < 1;
        return new TemporaryItem { Definition = definition, Durability = isPiece ? 1 : definition.Durability };
    }

    [GeneratedRegex(@"^floor\(\((?<formula>.+)\) \* (?<price>[1-9][0-9]*) / (?<divisor>[1-9][0-9]*)\)$", RegexOptions.CultureInvariant)]
    private static partial Regex OwnFormula();
}
