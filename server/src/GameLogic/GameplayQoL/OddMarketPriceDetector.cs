// <copyright file="OddMarketPriceDetector.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.GameplayQoL;

using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerShopCurrencies;

/// <summary>
/// Detects suspiciously low or mistyped Personal Store prices (e.g. missing trailing zeros on high-tier items)
/// and produces localized EN/VI warnings before the player opens their store.
/// </summary>
public static class OddMarketPriceDetector
{
    /// <summary>Minimum Zen threshold below which high-value items trigger an odd-price warning.</summary>
    public const int LowZenThreshold = 10_000;

    /// <summary>
    /// Checks whether <paramref name="price"/> looks unusually low for <paramref name="item"/>.
    /// </summary>
    /// <param name="item">The item being priced.</param>
    /// <param name="price">The proposed store price.</param>
    /// <param name="warningEn">English warning message.</param>
    /// <param name="warningVi">Vietnamese warning message.</param>
    /// <returns><see langword="true"/> if an odd-price warning should be shown.</returns>
    public static bool TryGetOddPriceWarning(
        Item item,
        ShopPrice price,
        out string warningEn,
        out string warningVi)
    {
        warningEn = string.Empty;
        warningVi = string.Empty;
        if (price.Amount <= 0 || item.Definition is not { } def)
        {
            return false;
        }

        var hasExcellent = item.ItemOptions?.Any(o => o.ItemOption?.OptionType == ItemOptionTypes.Excellent) ?? false;
        var hasAncient = (item.ItemSetGroups?.Count ?? 0) > 0;
        var hasSocket = item.SocketCount > 0;
        var isWing = def.Group == 12 && def.Number >= 0 && def.Name.ValueInNeutralLanguageAsSpan.Contains("Wing", StringComparison.OrdinalIgnoreCase);
        var isHighTier = hasExcellent || hasAncient || hasSocket || isWing || item.Level >= 7;

        if (price.Kind == ShopPriceKind.Zen)
        {
            var expectedFloor = Math.Max(LowZenThreshold, def.Value / 2);
            if (isHighTier && price.Amount <= LowZenThreshold)
            {
                warningEn = $"Warning: {price.Amount:N0} Zen looks unusually low for this item. Double-check your price before opening your store.";
                warningVi = $"Cảnh báo: Giá {price.Amount:N0} Zen có vẻ quá thấp cho vật phẩm này. Hãy kiểm tra lại giá trước khi mở cửa hàng.";
                return true;
            }

            if (def.Value >= 50_000 && price.Amount < expectedFloor / 4)
            {
                warningEn = $"Warning: {price.Amount:N0} Zen is far below this item's normal value. Double-check for missing zeros.";
                warningVi = $"Cảnh báo: Giá {price.Amount:N0} Zen thấp hơn nhiều so với giá trị vật phẩm. Hãy kiểm tra xem có thiếu số 0 không.";
                return true;
            }

            return false;
        }

        if (isHighTier && price.Amount == 1 && (hasAncient || isWing || item.Level >= 9))
        {
            warningEn = $"Warning: Price of 1 looks unusually low for this high-tier item. Double-check before opening your store.";
            warningVi = $"Cảnh báo: Giá 1 có vẻ quá thấp cho vật phẩm cấp cao này. Hãy kiểm tra lại trước khi mở cửa hàng.";
            return true;
        }

        return false;
    }
}
