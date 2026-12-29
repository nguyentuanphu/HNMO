// <copyright file="CashShopSettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

/// <summary>The settings of the cash shop.</summary>
public class CashShopSettings
{
    /// <summary>Gets or sets a value indicating whether players can buy something for others.</summary>
    public bool IsGiftingEnabled { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether a player can send a gift to its own account.</summary>
    public bool CanGiftToOwnAccount { get; set; } = true;

    /// <summary>Gets or sets the highest number of entries in the storage of an account, with the gifts. 0 means that there is no limit.</summary>
    public int MaximumStorageItems { get; set; }

    /// <summary>Gets or sets the welcome coin amount granted once on account creation. <c>0</c> disables welcome coins.</summary>
    public int WelcomeCoins { get; set; }

    /// <summary>Gets or sets a value indicating whether new coin minting is locked. While locked, pending coin grants wait intact and existing coins remain spendable.</summary>
    public bool CoinMintingLocked { get; set; }

    /// <summary>Gets or sets a value indicating whether gifting is blocked for accounts that used the test speed-up.</summary>
    public bool BlockGiftingAfterTestSpeedUp { get; set; } = true;
}
