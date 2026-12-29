// <copyright file="ItemPriceCalculator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Configuration.Items;

/// <summary>
/// Calculates what merchants ask and pay for items, and what a repair costs.
/// </summary>
public sealed class ItemPriceCalculator
{
    private const long Limit = 3_000_000_000;
    private const long MaximumRepairBase = 400_000_000;
    private const int DropLevelPerItemLevel = 3;
    private const int ExcellentDropLevel = 25;

    private static readonly int[] HighLevelDropLevels = [0, 0, 0, 0, 0, 4, 10, 25, 45, 65, 95, 135, 185, 245, 305, 365];

    private readonly IItemPriceFormulaEvaluator? _formulas;

    /// <summary>
    /// Initializes a new instance of the <see cref="ItemPriceCalculator"/> class.
    /// </summary>
    /// <param name="formulas">Evaluates the price formulas. Without it, items with a formula can't be priced.</param>
    public ItemPriceCalculator(IItemPriceFormulaEvaluator? formulas = null)
    {
        this._formulas = formulas;
    }

    /// <summary>Calculates the price before quantity and options.</summary>
    /// <param name="item">The item.</param>
    /// <returns>The base price.</returns>
    /// <exception cref="InvalidOperationException">The item has a price formula, but nothing evaluates it.</exception>
    public long CalculateBasePrice(IPricedItem item)
    {
        var definition = item.PriceDefinition ?? ItemPriceRule.Default;
        if (definition.PricePerLevel.TryGetValue(item.Level, out var fixedPrice))
        {
            return ToPrice(fixedPrice);
        }

        var dropLevel = item.DropLevel + (DropLevelPerItemLevel * item.Level) + (item.IsExcellent ? ExcellentDropLevel : 0);
        var automaticPrice = CalculateAutomaticPrice(item, dropLevel);
        if (string.IsNullOrWhiteSpace(definition.BasePriceFormula))
        {
            return automaticPrice;
        }

        var formulas = this._formulas ?? throw new InvalidOperationException("Nothing evaluates price formulas.");
        var variables = new ItemPriceVariables(
            item.Level,
            GetPieces(item),
            item.BaseDurability,
            item.Value,
            dropLevel,
            item.OptionLevel,
            item.OptionCount,
            item.HealthRecoveryOptionLevel,
            automaticPrice);
        return ToPrice(formulas.Evaluate(definition.BasePriceFormula, variables));
    }

    /// <summary>Calculates the price to buy the item, before rounding.</summary>
    /// <param name="item">The item.</param>
    /// <returns>The price.</returns>
    public long CalculateBuyingPrice(IPricedItem item)
    {
        var modifiers = (item.PriceDefinition ?? ItemPriceRule.Default).Modifiers;
        var price = ScaleByQuantity(this.CalculateBasePrice(item), item);
        if (item.HasSkill && modifiers.HasFlag(ItemPriceModifiers.Skill))
        {
            price = Raise(price, 1.5);
        }

        if (item.HasLuck && modifiers.HasFlag(ItemPriceModifiers.Luck))
        {
            price = RaiseByPercent(price, 25);
        }

        if (item.OptionLevel > 0 && modifiers.HasFlag(ItemPriceModifiers.Option))
        {
            price = Raise(price, item.OptionLevel == 1 ? 0.6 : 0.7 * Math.Pow(2, item.OptionLevel - 1));
        }

        for (var i = 0; i < item.WingOptionCount && modifiers.HasFlag(ItemPriceModifiers.WingOption); i++)
        {
            price = Raise(price, 0.25);
        }

        for (var i = 0; i < item.ExcellentOptionCount && modifiers.HasFlag(ItemPriceModifiers.Excellent); i++)
        {
            price = RaiseByPercent(price, 100);
        }

        return item.HasGuardianOption ? RaiseByPercent(price, 16) : price;
    }

    /// <summary>Calculates the price to buy the item.</summary>
    /// <param name="item">The item.</param>
    /// <returns>The rounded price.</returns>
    public long CalculateFinalBuyingPrice(IPricedItem item) => Round(this.CalculateBuyingPrice(item));

    /// <summary>Calculates what a merchant pays for the item.</summary>
    /// <param name="item">The item.</param>
    /// <returns>The rounded price.</returns>
    public long CalculateSellingPrice(IPricedItem item)
    {
        var price = DivideDown(this.CalculateBuyingPrice(item), 3);
        if (item.PriceDefinition?.SellingPriceRounding == ItemPriceRounding.Tens)
        {
            return DivideDown(price, 10) * 10;
        }

        var maximum = ItemDurability.GetMaximumOfOnePiece(item);
        if (!item.IsTrainablePet && maximum > 1 && item.Durability < maximum)
        {
            price -= (long)(price * 0.6 * (1.0f - ((float)item.Durability / (float)maximum)));
        }

        return Round(price);
    }

    /// <summary>Calculates the price to repair the item. Even an undamaged item costs a little.</summary>
    /// <param name="item">The item.</param>
    /// <param name="npcDiscount">Whether a merchant repairs it, which is cheaper than doing it in the inventory.</param>
    /// <returns>The rounded price.</returns>
    public long CalculateRepairPrice(IPricedItem item, bool npcDiscount)
    {
        var maximum = ItemDurability.GetMaximumOfOnePiece(item);
        if (maximum == 0)
        {
            return 0;
        }

        var basePrice = Round(Math.Min(DivideDown(this.CalculateFinalBuyingPrice(item), item.IsTrainablePet ? 1 : 3), MaximumRepairBase));
        var root = (float)Math.Sqrt(basePrice);
        var missing = Math.Max(0.0f, 1.0f - ((float)GetPieces(item) / (float)maximum));
        var price = (3.0f * root * MathF.Sqrt(root) * missing) + 1.0f;
        if (item.Durability <= 0)
        {
            price *= item.IsTrainablePet ? 2.0f : 1.4f;
        }

        if (!npcDiscount)
        {
            price *= 2.5f;
        }

        return Math.Max(0L, Round((long)price));
    }

    private static long CalculateAutomaticPrice(IPricedItem item, int dropLevel)
    {
        Int128 level = dropLevel + (item.Level is >= 0 and <= 15 ? HighLevelDropLevels[item.Level] : 0);
        var volume = (level + 40) * level * level;
        return ToPrice(item.IsWing ? (volume * 11) + 40_000_000 : DivideDown(volume, 8) + 100);
    }

    private static long ScaleByQuantity(long price, IPricedItem item)
    {
        var quantity = item.PriceDefinition?.Quantity ?? ItemPriceQuantityScaling.None;
        if (quantity == ItemPriceQuantityScaling.ByFillRatio && item.BaseDurability > 0)
        {
            return ToPrice(DivideDown((Int128)price * GetPieces(item), item.BaseDurability));
        }

        var isStack = item.IsStackable && item.Durability > 1 && item.BaseDurability <= 1;
        return quantity == ItemPriceQuantityScaling.PerPiece || isStack ? ToPrice((Int128)price * GetPieces(item)) : price;
    }

    private static int GetPieces(IPricedItem item) => (int)Math.Min(255, Math.Ceiling(item.Durability));

    private static long Raise(long price, double factor) => (long)Math.Clamp(price + Math.Floor(factor * price), -Limit, Limit);

    private static long RaiseByPercent(long price, int percent) => ToPrice(price + DivideDown((Int128)price * percent, 100));

    private static long ToPrice(Int128 value) => (long)Int128.Clamp(value, -Limit, Limit);

    private static long Round(long price) => price switch
    {
        >= 1000 => price / 100 * 100,
        >= 100 => price / 10 * 10,
        _ => price,
    };

    private static long DivideDown(long value, int divisor) => (long)DivideDown((Int128)value, divisor);

    private static Int128 DivideDown(Int128 value, int divisor)
    {
        var (quotient, remainder) = Int128.DivRem(value, divisor);
        return remainder < 0 ? quotient - 1 : quotient;
    }
}
