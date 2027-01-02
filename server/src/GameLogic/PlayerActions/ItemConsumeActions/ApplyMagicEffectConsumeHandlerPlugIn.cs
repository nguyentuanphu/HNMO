// <copyright file="ApplyMagicEffectConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Attributes;

/// <summary>
/// <see cref="IItemConsumeHandlerPlugIn"/> for <see cref="Item"/>s which have a defined <see cref="ItemDefinition.ConsumeEffect"/>.
/// </summary>
public class ApplyMagicEffectConsumeHandlerPlugIn : BaseConsumeHandlerPlugIn
{
    /// <inheritdoc />
    public override ItemIdentifier Key => new(0xFF, 0xFF);

    /// <inheritdoc />
    public override async ValueTask<bool> ConsumeItemAsync(Player player, Item item, Item? targetItem, FruitUsage fruitUsage)
    {
        if (item.Definition?.ConsumeEffect is not { } effectDefinition)
        {
            return false;
        }

        return await this.ConsumeItemCoreAsync(player, item, targetItem, fruitUsage, effectDefinition).ConfigureAwait(false);
    }

    /// <summary>
    /// Consumes the item at the specified slot with the specified effect and reduces its durability by one.
    /// If the durability has reached 0, the item is getting destroyed.
    /// If a target slot is specified, the consumption targets the item on this slot (e.g. upgrade of an item by a jewel).
    /// </summary>
    /// <param name="player">The player which is consuming.</param>
    /// <param name="item">The item which gets consumed.</param>
    /// <param name="targetItem">The item which is the target of the consumption (e.g. upgrade target of a jewel).</param>
    /// <param name="fruitUsage">In case the item is a fruit, this parameter defines how the fruit should be used.</param>
    /// <param name="effectDefinition">The effect definition.</param>
    /// <param name="needsPowerUps">Whether an effect without power-ups is a fault of the configuration. Some effects have none, because the game looks for the effect itself.</param>
    /// <returns>
    /// The success of the consumption.
    /// </returns>
    protected async ValueTask<bool> ConsumeItemCoreAsync(Player player, Item item, Item? targetItem, FruitUsage fruitUsage, MagicEffectDefinition effectDefinition, bool needsPowerUps = true)
    {
        if ((needsPowerUps && !effectDefinition.PowerUpDefinitions.Any())
            || effectDefinition.Duration?.ConstantValue.Value is not { } durationInSeconds)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.ItemEffectNotFound)).ConfigureAwait(false);
            return false;
        }

        if (await ExperienceBoostCheck.RefusesAsync(player, effectDefinition).ConfigureAwait(false))
        {
            return false;
        }

        if (player.MagicEffectList.TryGetActiveEffectOfSubType(effectDefinition.SubType) is { } existingEffect)
        {
            if (existingEffect.IsPurchased)
            {
                // The item is kept: it would end the time which the player bought in the cash shop.
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.PurchasedBoostIsActive)).ConfigureAwait(false);
                return false;
            }

            await existingEffect.DisposeAsync().ConfigureAwait(false);
        }

        var boosts = effectDefinition.PowerUpDefinitions
            .Where(def => def.Boost is not null && def.TargetAttribute is not null)
            .Select(def => new MagicEffect.ElementWithTarget(player.Attributes!.CreateElement(def), def.TargetAttribute!))
            .ToArray();
        if (needsPowerUps && boosts.Length == 0)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.ItemEffectNotFound)).ConfigureAwait(false);
            return false;
        }

        if (!await base.ConsumeItemAsync(player, item, targetItem, fruitUsage).ConfigureAwait(false))
        {
            return false;
        }

        var effect = new MagicEffect(TimeSpan.FromSeconds(durationInSeconds), effectDefinition, boosts!) { KeepsAcrossLogout = true };
        await player.MagicEffectList.AddEffectAsync(effect).ConfigureAwait(false);
        return true;
    }
}