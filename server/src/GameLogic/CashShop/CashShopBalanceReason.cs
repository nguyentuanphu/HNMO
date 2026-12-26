// <copyright file="CashShopBalanceReason.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.CashShop;

/// <summary>The source of an already-applied direct account balance change.</summary>
public enum CashShopBalanceReason
{
    /// <summary>An extra vault purchase.</summary>
    ExtraVault,

    /// <summary>A purchase from the item market.</summary>
    MarketPurchase,

    /// <summary>A payment received from an item-market sale.</summary>
    MarketSale,

    /// <summary>A payment to another character's store.</summary>
    PlayerStorePurchase,

    /// <summary>A payment received for a character-store sale.</summary>
    PlayerStoreSale,

    /// <summary>A reset payment.</summary>
    Reset,

    /// <summary>A relife payment.</summary>
    Relife,

    /// <summary>A stat-clearing payment.</summary>
    ClearStats,

    /// <summary>A master-skill-clearing payment.</summary>
    ClearMaster,

    /// <summary>Goblin Points earned for play time.</summary>
    PlayTime,

    /// <summary>A payment to unlock bigger stacks of a kind of items.</summary>
    StackUnlock,

    /// <summary>The item market's one-off access fee.</summary>
    MarketAccess,

    /// <summary>An escrow contract payment, seller security bond, or reservation service fee.</summary>
    Escrow,

    /// <summary>A cash shop package purchase rollback refund.</summary>
    CashShopPurchase,

    /// <summary>A VIP purchase rollback refund.</summary>
    VipRefund,

    /// <summary>The Goblin Points which come with a cash shop package.</summary>
    PackageBonus,
}
