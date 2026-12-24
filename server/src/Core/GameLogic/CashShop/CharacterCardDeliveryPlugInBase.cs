// <copyright file="CharacterCardDeliveryPlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.CashShop;

/// <summary>A card which lets an account create characters of a class.</summary>
/// <param name="key">The item of the card.</param>
/// <param name="classNumber">The number of the class.</param>
public abstract class CharacterCardDeliveryPlugInBase(ItemIdentifier key, byte classNumber) : ICashShopProductDeliveryPlugIn
{
    /// <inheritdoc />
    public ItemIdentifier Key => key;

    /// <inheritdoc />
    public ValueTask<CashShopUseResult> DeliverAsync(Player player, CashShopProduct product)
    {
        if (player.Account is not { } account || this.FindClass(player) is not { } characterClass || account.UnlockedCharacterClasses.Contains(characterClass))
        {
            return new(CashShopUseResult.CannotUse);
        }

        account.UnlockedCharacterClasses.Add(characterClass);
        return new(CashShopUseResult.Success);
    }

    /// <inheritdoc />
    public ValueTask DeliveredAsync(Player player, CashShopProduct product)
    {
        var name = this.FindClass(player)?.Name.GetTranslation(PlayerMessage.Culture ?? CultureInfo.CurrentUICulture);
        player.ShowMessage(string.Format(PlayerMessage.Culture, PlayerMessage.CashShopCharacterClassUnlocked, name));
        return default;
    }

    private CharacterClass? FindClass(Player player) => player.GameContext.Configuration.CharacterClasses.FirstOrDefault(x => x.Number == classNumber);
}
