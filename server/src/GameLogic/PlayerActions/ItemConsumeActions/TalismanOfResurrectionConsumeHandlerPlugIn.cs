// <copyright file="TalismanOfResurrectionConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HNMO.GameLogic.PlugIns;
using HNMO.PlugIns;

/// <summary>
/// Consume handler for the Talisman of Resurrection. It returns the player to the place of the last death.
/// </summary>
[Guid("E1B3F0A4-6D5C-4B0E-8D0B-0C7A5F2B9E61")]
[PlugIn]
[Display(Name = nameof(PlugInResources.TalismanOfResurrectionConsumeHandlerPlugIn_Name), Description = nameof(PlugInResources.TalismanOfResurrectionConsumeHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class TalismanOfResurrectionConsumeHandlerPlugIn : BaseConsumeHandlerPlugIn, IAttackableGotKilledPlugIn
{
    private readonly ConditionalWeakTable<HNMO.DataModel.Entities.Character, TalismanPlace> _placesOfDeath = new();

    /// <inheritdoc />
    public override ItemIdentifier Key => ItemConstants.TalismanOfResurrection;

    /// <inheritdoc />
    public ValueTask AttackableGotKilledAsync(IAttackable killed, IAttacker? killer)
    {
        if (killed is Player { SelectedCharacter: { } character } player && TalismanPlace.OfPlayer(player) is { } place)
        {
            this._placesOfDeath.AddOrUpdate(character, place);
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public override async ValueTask<bool> ConsumeItemAsync(Player player, Item item, Item? targetItem, FruitUsage fruitUsage)
    {
        if (!this.CheckPreconditions(player, item) || player.SelectedCharacter is not { } character)
        {
            return false;
        }

        if (!this._placesOfDeath.TryGetValue(character, out var place))
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.TalismanNoPlaceOfDeath)).ConfigureAwait(false);
            return false;
        }

        if (TalismanPlace.OfPlayer(player) is null)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.TalismanNotUsableHere)).ConfigureAwait(false);
            return false;
        }

        if (place.GetRefusal(player) is { } refusal)
        {
            await player.ShowBlueMessageAsync(refusal).ConfigureAwait(false);
            return false;
        }

        await this.ConsumeSourceItemAsync(player, item).ConfigureAwait(false);
        this._placesOfDeath.Remove(character);
        await place.ReturnAsync(player, TalismanPlace.ForgetPlaceOfDeath).ConfigureAwait(false);
        return true;
    }
}
