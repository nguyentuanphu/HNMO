// <copyright file="VipOperationStatus.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Vip;

/// <summary>Result status returned by VIP quote, purchase, reconciliation, and daily-claim operations.</summary>
public enum VipOperationStatus
{
    /// <summary>Operation succeeded or is quoted cleanly.</summary>
    Ok = 0,

    /// <summary>VIP is disabled.</summary>
    Disabled = 1,

    /// <summary>Closing mode refuses new purchases or new daily claims.</summary>
    Closing = 2,

    /// <summary>Current realm does not support Cash Shop coin offers or coin daily bonuses.</summary>
    NoCashShop = 3,

    /// <summary>Player has open trade or crafting items.</summary>
    Busy = 4,

    /// <summary>Offer or tier configuration is missing or invalid.</summary>
    InvalidOffer = 5,

    /// <summary>A different VIP tier is currently active.</summary>
    DifferentTierActive = 6,

    /// <summary>A previous purchase has an unconfirmed or pending debit and blocks further mutations.</summary>
    Pending = 7,

    /// <summary>Payment identifier was already used for a different offer/price/currency.</summary>
    PaymentIdMismatch = 8,

    /// <summary>Payment identifier was already completed and applied (idempotent replay).</summary>
    AlreadyCompleted = 9,

    /// <summary>Player has insufficient coins or coin debit was rejected cleanly.</summary>
    InsufficientCoins = 10,

    /// <summary>Daily reward is unavailable, already claimed today, or cooling down across a timezone change.</summary>
    DailyUnavailable = 11,

    /// <summary>Daily grant was durably recorded and is waiting to finish crediting the wallet.</summary>
    DailyPending = 12,
}
