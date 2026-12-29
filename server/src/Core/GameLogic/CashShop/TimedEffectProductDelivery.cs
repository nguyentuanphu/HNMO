// <copyright file="TimedEffectProductDelivery.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.CashShop;

/// <summary>Delivers purchased time-limited boost products directly as persistent character timed effects.</summary>
/// <param name="key">The item identifier handled by this delivery instance.</param>
public sealed class TimedEffectProductDelivery(ItemIdentifier key) : ICashShopProductDeliveryPlugIn
{
    /// <inheritdoc />
    public ItemIdentifier Key => key;

    /// <inheritdoc />
    public bool CanDeliver(CashShopProduct product)
        => product.Duration > TimeSpan.Zero
            && product.ItemDefinition?.ConsumeEffect is { } effect
            && HasPositivePower(effect);

    /// <inheritdoc />
    public async ValueTask<CashShopUseResult> DeliverAsync(Player player, CashShopProduct product)
    {
        if (product.ItemDefinition?.ConsumeEffect is not { } definition)
        {
            return CashShopUseResult.CannotUse;
        }

        var (result, finish, _) = await DeliverWithRollbackAsync(player, product, definition).ConfigureAwait(false);
        if (result == CashShopUseResult.Success)
        {
            await finish().ConfigureAwait(false);
        }

        return result;
    }

    /// <inheritdoc />
    public ValueTask DeliveredAsync(Player player, CashShopProduct product) => default;

    /// <summary>Returns whether <paramref name="definition"/> grants at least one non-zero power-up effect.</summary>
    /// <param name="definition">The magic effect definition.</param>
    /// <returns><c>true</c> if non-zero power-up exists.</returns>
    internal static bool HasPositivePower(MagicEffectDefinition definition)
        => definition.PowerUpDefinitions.Any(p => p.Boost is { } boost && (boost.ConstantValue.Value != 0f || boost.RelatedValues.Count > 0));

    /// <summary>Delivers a timed effect product and returns a rollback delegate for persistence failures.</summary>
    /// <param name="player">The claiming player.</param>
    /// <param name="product">The cash-shop product.</param>
    /// <param name="definition">The magic effect definition to activate.</param>
    /// <param name="timeProvider">Optional clock override; defaults to <see cref="IGameContext.Clock"/>.</param>
    /// <returns>The delivery result, post-save action, and optional rollback delegate.</returns>
    internal static async ValueTask<(CashShopUseResult Result, Func<ValueTask> Finish, Func<ValueTask>? Rollback)> DeliverWithRollbackAsync(
        Player player,
        CashShopProduct product,
        MagicEffectDefinition definition,
        TimeProvider? timeProvider = null)
    {
        if (player.SelectedCharacter is not { } character || product.Duration <= TimeSpan.Zero || !HasPositivePower(definition))
        {
            return (CashShopUseResult.CannotUse, () => default, null);
        }

        var nowUtc = CharacterTimedEffectRestore.NormalizeUtc(timeProvider?.GetUtcNow().UtcDateTime ?? player.GameContext.Clock.UtcNow);
        var addedDuration = product.Duration * Math.Max(product.Quantity, 1);
        var activeEffects = player.MagicEffectList.ActiveEffects;

        var sameIdEffect = activeEffects.FirstOrDefault(x => x.Id == definition.Number);
        var conflictingEffect = sameIdEffect is null && definition.SubType != 0
            ? activeEffects.FirstOrDefault(x => x.Id != definition.Number && x.Definition.SubType == definition.SubType)
            : null;

        if (conflictingEffect is { IsPurchased: true })
        {
            return (CashShopUseResult.CannotUse, () =>
            {
                player.ShowMessage(() => PlayerMessage.PurchasedBoostIsActive);
                return default;
            }, null);
        }

        var totalDuration = addedDuration;
        if (sameIdEffect is not null)
        {
            var existingRemaining = sameIdEffect.ExpiresAtUtc is { } existingExpiry
                ? CharacterTimedEffectRestore.NormalizeUtc(existingExpiry) - nowUtc
                : TimeSpan.Zero;
            if (existingRemaining > TimeSpan.Zero)
            {
                totalDuration += existingRemaining;
            }
        }

        var newExpiresAtUtc = nowUtc + totalDuration;
        var replacement = player.CreateOwnEffect(definition, totalDuration);
        if (replacement is null)
        {
            return (CashShopUseResult.CannotUse, () => default, null);
        }

        replacement.KeepsAcrossLogout = true;
        replacement.IsPurchased = true;
        replacement.ExpiresAtUtc = newExpiresAtUtc;

        var removedEffect = sameIdEffect ?? conflictingEffect;
        if (removedEffect is not null)
        {
            await player.MagicEffectList.RemoveEffectAsync(removedEffect.Id).ConfigureAwait(false);
            if (removedEffect is IDisposable disposable)
            {
                disposable.Dispose();
            }
        }

        await player.MagicEffectList.AddEffectAsync(replacement).ConfigureAwait(false);

        var existingRow = character.TimedEffects.FirstOrDefault(x => x.EffectNumber == definition.Number);
        var createdRow = existingRow is null;
        (DateTime ExpiresAtUtc, float Value, bool IsPurchased)? previousRowState = existingRow is null
            ? null
            : (existingRow.ExpiresAtUtc, existingRow.Value, existingRow.IsPurchased);

        var conflictingRow = conflictingEffect is not null
            ? character.TimedEffects.FirstOrDefault(x => x.EffectNumber == conflictingEffect.Id)
            : null;
        (short EffectNumber, DateTime ExpiresAtUtc, float Value, bool IsPurchased)? conflictingRowState = conflictingRow is null
            ? null
            : (conflictingRow.EffectNumber, conflictingRow.ExpiresAtUtc, conflictingRow.Value, conflictingRow.IsPurchased);

        if (conflictingRow is not null)
        {
            character.TimedEffects.Remove(conflictingRow);
            await player.PersistenceContext.DeleteAsync(conflictingRow).ConfigureAwait(false);
        }

        var targetRow = existingRow;
        if (targetRow is null)
        {
            targetRow = player.PersistenceContext.CreateNew<CharacterTimedEffect>();
            targetRow.EffectNumber = definition.Number;
            character.TimedEffects.Add(targetRow);
        }

        targetRow.ExpiresAtUtc = newExpiresAtUtc;
        targetRow.IsPurchased = true;

        return (CashShopUseResult.Success, () =>
        {
            player.ShowMessage(() => string.Format(player.Culture, PlayerMessage.CashShopBoostStarted, definition.Name.GetTranslation(player.Culture)));
            return default;
        }, async () =>
        {
            await player.MagicEffectList.RemoveEffectAsync(replacement.Id).ConfigureAwait(false);
            if (removedEffect is not null && removedEffect is not IDisposable)
            {
                await player.MagicEffectList.AddEffectAsync(removedEffect).ConfigureAwait(false);
            }

            if (createdRow)
            {
                character.TimedEffects.Remove(targetRow);
                await player.PersistenceContext.DeleteAsync(targetRow).ConfigureAwait(false);
            }
            else if (previousRowState is { } prev)
            {
                targetRow.ExpiresAtUtc = prev.ExpiresAtUtc;
                targetRow.Value = prev.Value;
                targetRow.IsPurchased = prev.IsPurchased;
            }

            if (conflictingRow is not null && conflictingRowState is { } prevConflict)
            {
                conflictingRow.EffectNumber = prevConflict.EffectNumber;
                conflictingRow.ExpiresAtUtc = prevConflict.ExpiresAtUtc;
                conflictingRow.Value = prevConflict.Value;
                conflictingRow.IsPurchased = prevConflict.IsPurchased;
                character.TimedEffects.Add(conflictingRow);
                player.PersistenceContext.Attach(conflictingRow);
            }
        });
    }
}
