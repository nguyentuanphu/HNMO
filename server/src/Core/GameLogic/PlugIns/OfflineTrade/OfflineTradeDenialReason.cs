// <copyright file="OfflineTradeDenialReason.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.OfflineTrade;

/// <summary>Outcome codes returned by <see cref="OfflineTradeEngine.EvaluateStart"/> in strict rule order.</summary>
public enum OfflineTradeDenialReason
{
    /// <summary>All checks passed.</summary>
    None = 0,

    /// <summary>The offline trade plug-in is disabled.</summary>
    Disabled = 1,

    /// <summary>The player has no selected character or map.</summary>
    NoCharacterSelected = 2,

    /// <summary>The character is dead.</summary>
    NotAlive = 3,

    /// <summary>The character is currently inside a mini-game.</summary>
    InMiniGame = 4,

    /// <summary>An offline session is already active for this account.</summary>
    AlreadyOffline = 5,

    /// <summary>The personal store is not open.</summary>
    StoreNotOpen = 6,

    /// <summary>The personal store has no items listed.</summary>
    StoreEmpty = 7,

    /// <summary>Safezone-only rule is active and the character is outside a safezone.</summary>
    NotInSafeZone = 8,

    /// <summary>The current map is not in the configured allowed maps.</summary>
    MapNotAllowed = 9,

    /// <summary>The character level is below the configured minimum.</summary>
    LevelTooLow = 10,

    /// <summary>The personal store prices use coins or jewels while disabled.</summary>
    CoinCurrenciesNotAllowed = 11,

    /// <summary>The character does not have enough Zen to pay <see cref="OfflineTradeConfiguration.OpenFeeZen"/>.</summary>
    NotEnoughZen = 12,
}
