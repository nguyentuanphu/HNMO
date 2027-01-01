// <copyright file="SummonerCardConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System.Runtime.InteropServices;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns;
using HNMO.PlugIns;

/// <summary>
/// Consume handler for the Summoner Character Card (<c>14:91</c>) when used directly from the inventory.
/// </summary>
[Guid("B91C4A7E-3D2F-4E81-9A5C-149100000001")]
[PlugIn]
[Display(Name = nameof(PlugInResources.SummonerCharacterCardDeliveryPlugIn_Name), Description = nameof(PlugInResources.SummonerCharacterCardDeliveryPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class SummonerCardConsumeHandlerPlugIn : BaseConsumeHandlerPlugIn
{
    private const byte SummonerNumber = 20;

    /// <inheritdoc />
    public override ItemIdentifier Key => SummonerCharacterCardDeliveryPlugIn.SummonerCharacterCard;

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

        if (account.UnlockedCharacterClasses.Any(c => c.Number == SummonerNumber))
        {
            var isVi = string.Equals(player.Culture?.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
            await player.ShowBlueMessageAsync(isVi
                ? "Lớp nhân vật này đã được mở khóa trên tài khoản của bạn."
                : "This character class is already unlocked on your account.").ConfigureAwait(false);
            return false;
        }

        if (player.GameContext.Configuration.CharacterClasses.FirstOrDefault(c => c.Number == SummonerNumber) is not { } characterClass)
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
