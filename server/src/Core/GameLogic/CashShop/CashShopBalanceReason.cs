// <copyright file="CashShopBalanceReason.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

/// <summary>Why the coins of an account change. The names are stored.</summary>
public enum CashShopBalanceReason
{
    /// <summary>Another page of the vault.</summary>
    ExtraVault,

    /// <summary>Something was bought on the market.</summary>
    MarketPurchase,

    /// <summary>Something was sold on the market.</summary>
    MarketSale,

    /// <summary>Something was bought in the store of a player.</summary>
    PlayerStorePurchase,

    /// <summary>Something was sold in the own store.</summary>
    PlayerStoreSale,

    /// <summary>A reset of the character.</summary>
    Reset,

    /// <summary>A new life of the character.</summary>
    Relife,

    /// <summary>The stats of the character begin anew.</summary>
    ClearStats,

    /// <summary>The master skills of the character begin anew.</summary>
    ClearMaster,

    /// <summary>Points for the time in the game.</summary>
    PlayTime,

    /// <summary>Items can be stacked.</summary>
    StackUnlock,

    /// <summary>The market can be used.</summary>
    MarketAccess,

    /// <summary>Coins which are held for somebody.</summary>
    Escrow,

    /// <summary>The coins of a purchase in the cash shop.</summary>
    CashShopPurchase,

    /// <summary>Coins which are given back for the VIP time.</summary>
    VipRefund,

    /// <summary>Bonus coins granted directly from a purchased package.</summary>
    PackageBonus,
}
