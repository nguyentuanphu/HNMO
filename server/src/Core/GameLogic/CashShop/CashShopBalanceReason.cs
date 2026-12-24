// <copyright file="CashShopBalanceReason.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

/// <summary>Why the coins of an account have changed.</summary>
public enum CashShopBalanceReason
{
    /// <summary>Somebody who runs the server has given or taken them.</summary>
    AdminGrant,

    /// <summary>They are for the time in the game.</summary>
    PlayTime,

    /// <summary>Something was bought in a personal store.</summary>
    PersonalStoreBuy,

    /// <summary>Something was sold in a personal store.</summary>
    PersonalStoreSell,

    /// <summary>They are the reward of an event.</summary>
    EventReward,

    /// <summary>They were given back.</summary>
    Refund,
}
