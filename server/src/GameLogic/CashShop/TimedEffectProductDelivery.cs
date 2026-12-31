// <copyright file="TimedEffectProductDelivery.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.CashShop;

/// <summary>
/// The delivery of a boost which was bought for a time, e.g. a seal for seven days: its effect starts at once.
/// </summary>
/// <remarks>
/// Like every kept effect, its end is a fixed point in time, so it also runs while the character is offline
/// (see <see cref="TimedEffectPersistence"/>). It's saved together with the removal of the storage item.
/// It's not a plugin and can't be deactivated.
/// </remarks>
internal sealed class TimedEffectProductDelivery : ICashShopProductDeliveryPlugIn
{
    /// <inheritdoc />
    public ItemIdentifier Key => default;

    /// <inheritdoc />
    public bool CanDeliver(CashShopProduct product) => product.IsTimedBoost() && product.CanBeDelivered();

    /// <inheritdoc />
    public async ValueTask<CashShopUseResult> DeliverAsync(Player player, CashShopProduct product)
    {
        if (product.ItemDefinition is not { IsActive: true, ConsumeEffect: { } definition }
            || player.Attributes is not { } attributes)
        {
            return CashShopUseResult.CannotUse;
        }

        var boosts = definition.PowerUpDefinitions
            .Where(def => def.Boost is not null && def.TargetAttribute is not null)
            .Select(def => new MagicEffect.ElementWithTarget(attributes.CreateElement(def), def.TargetAttribute!))
            .ToArray();
        if (boosts.Length == 0)
        {
            return CashShopUseResult.CannotUse;
        }

        if (await ExperienceBoostCheck.RefusesAsync(player, definition).ConfigureAwait(false))
        {
            return CashShopUseResult.CannotUse;
        }

        var duration = product.Duration * Math.Max(product.Quantity, 1);
        var existing = player.MagicEffectList.TryGetEffect(definition.Number, out var sameEffect) ? sameEffect
            : definition.SubType != 0 ? player.MagicEffectList.TryGetActiveEffectOfSubType(definition.SubType)
            : null;
        if (existing is not null)
        {
            if (existing.Id == definition.Number)
            {
                // The same boost again adds its time.
                duration += existing.TimeLeft;
            }
            else if (existing.IsPurchased)
            {
                // Only one boost of this kind works at a time. The product stays in the storage for later.
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.PurchasedBoostIsActive)).ConfigureAwait(false);
                return CashShopUseResult.CannotUse;
            }
            else
            {
                // A boost of a consumed item gives way to the one which was bought.
            }

            await existing.DisposeAsync().ConfigureAwait(false);
        }

        var effect = new MagicEffect(duration, definition, boosts) { KeepsAcrossLogout = true, IsPurchased = true };
        await player.MagicEffectList.AddEffectAsync(effect).ConfigureAwait(false);
        return CashShopUseResult.Success;
    }

    /// <inheritdoc />
    public ValueTask DeliveredAsync(Player player, CashShopProduct product)
    {
        var name = product.ItemDefinition is { } definition ? ItemExpiration.GetName(definition, product.ItemLevel, player.Culture) : string.Empty;
        return player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.TimedBoostStarted), name);
    }
}
