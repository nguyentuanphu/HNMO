// <copyright file="CharacterCardDeliveryPlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

using System.Globalization;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.CashShop;

/// <summary>Base class for the cards with which an account can create characters of one more class.</summary>
/// <param name="cardName">The name of the card.</param>
/// <param name="classNumber">The number of the class.</param>
/// <remarks>Missing: the group and the number of the cards. The specification only has their names, so a card is found by its English name.</remarks>
public abstract class CharacterCardDeliveryPlugInBase(string cardName, byte classNumber) : ICashShopProductDeliveryPlugIn
{
    /// <inheritdoc />
    public ValueTask DeliverAsync(CashShopProductDelivery delivery)
    {
        if (delivery.Result is not null || delivery.Product.ItemDefinition?.Name.GetTranslation(CultureInfo.InvariantCulture) != cardName)
        {
            return default;
        }

        var player = delivery.Player;
        if (player.Account is not { } account
            || player.GameContext.Configuration.CharacterClasses.FirstOrDefault(x => x.Number == classNumber) is not { } characterClass
            || account.UnlockedCharacterClasses.Contains(characterClass))
        {
            delivery.Refuse(CashShopUseResult.CannotUse);
            return default;
        }

        account.UnlockedCharacterClasses.Add(characterClass);
        delivery.Complete(
            () =>
            {
                account.UnlockedCharacterClasses.Remove(characterClass);
                return default;
            },
            () =>
            {
                player.ShowMessage(string.Format(PlayerMessage.Culture, PlayerMessage.CashShopCharacterClassUnlocked, characterClass.Name.GetTranslation(PlayerMessage.Culture ?? CultureInfo.CurrentUICulture)));
                return default;
            });
        return default;
    }
}
