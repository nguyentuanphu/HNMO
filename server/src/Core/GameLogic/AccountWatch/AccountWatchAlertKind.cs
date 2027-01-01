// <copyright file="AccountWatchAlertKind.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.AccountWatch;

/// <summary>Alert categories supported by the account watch service for absent players.</summary>
public enum AccountWatchAlertKind
{
    /// <summary>Character died.</summary>
    Death = 0,

    /// <summary>Inventory bag is full.</summary>
    FullBag = 1,

    /// <summary>Healing/mana potions are running low.</summary>
    LowPotions = 2,

    /// <summary>A rare item dropped.</summary>
    RareDrop = 3,

    /// <summary>An upcoming scheduled event is about to start.</summary>
    UpcomingEvent = 4,
}
