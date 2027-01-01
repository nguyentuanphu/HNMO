// <copyright file="RageFighterCardConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System.Runtime.InteropServices;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns;
using HNMO.PlugIns;

/// <summary>
/// Consume handler for the Rage Fighter Character Card (<c>14:169</c>) when used directly from the inventory.
/// </summary>
[Guid("B91C4A7E-3D2F-4E81-9A5C-141690000002")]
[PlugIn]
[Display(Name = nameof(PlugInResources.RageFighterCharacterCardDeliveryPlugIn_Name), Description = nameof(PlugInResources.RageFighterCharacterCardDeliveryPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class RageFighterCardConsumeHandlerPlugIn : BaseConsumeHandlerPlugIn
{
    private const byte RageFighterNumber = 24;

    /// <inheritdoc />
    public override ItemIdentifier Key => RageFighterCharacterCardDeliveryPlugIn.RageFighterCharacterCard;

    /// <inheritdoc />
    public override async ValueTask<bool> ConsumeItemAsync(Player player, Item item, Item? targetItem, FruitUsage fruitUsage)
    {
        if (!this.CheckPreconditions(player, item))
        {
            return false;
        }

        if (player.Account is not { } account)
        {
            return false;
        }

        if (account.UnlockedCharacterClasses.Any(c => c.Number == RageFighterNumber))
        {
            var isVi = string.Equals(player.Culture?.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
            await player.ShowBlueMessageAsync(isVi
                ? "Lớp nhân vật này đã được mở khóa trên tài khoản của bạn."
                : "This character class is already unlocked on your account.").ConfigureAwait(false);
            return false;
        }

        if (player.GameContext.Configuration.CharacterClasses.FirstOrDefault(c => c.Number == RageFighterNumber) is not { } characterClass)
        {
            return false;
        }

        account.UnlockedCharacterClasses.Add(characterClass);
        await this.ConsumeSourceItemAsync(player, item).ConfigureAwait(false);
        var className = characterClass.Name.GetTranslation(player.Culture);
        await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.CashShopCharacterClassUnlocked), className).ConfigureAwait(false);
        return true;
    }
}
