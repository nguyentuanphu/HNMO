// <copyright file="OfflineTradeEngine.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.OfflineTrade;

/// <summary>Pure validation and expiry rules for offline personal store (<c>/offtrade</c>) sessions.</summary>
public static class OfflineTradeEngine
{
    /// <summary>Evaluates the 12 ordered eligibility rules for starting an <c>/offtrade</c> session.</summary>
    /// <param name="config">The active plug-in configuration (or <c>null</c> to use defaults).</param>
    /// <param name="isPlugInActive">Whether <see cref="OfflineTradePlugIn"/> is enabled.</param>
    /// <param name="hasCharacter">Whether the player has both <c>SelectedCharacter</c> and <c>CurrentMap</c>.</param>
    /// <param name="isAlive">Whether the character is alive.</param>
    /// <param name="isInMiniGame">Whether the character is inside a mini-game.</param>
    /// <param name="alreadyOffline">Whether an offline session already exists for the account.</param>
    /// <param name="isStoreOpen">Whether the personal store is currently open.</param>
    /// <param name="storeItemCount">The number of items currently offered in the store.</param>
    /// <param name="isSafeZone">Whether the character stands on a safezone tile.</param>
    /// <param name="mapNumber">The current map number.</param>
    /// <param name="level">The character level.</param>
    /// <param name="usesNonZenCurrency">Whether any store item is priced in non-Zen currency.</param>
    /// <param name="zen">The character's current Zen in inventory.</param>
    /// <returns>The strict rule-ordered <see cref="OfflineTradeDecision"/>.</returns>
    public static OfflineTradeDecision EvaluateStart(
        OfflineTradeConfiguration? config,
        bool isPlugInActive,
        bool hasCharacter,
        bool isAlive,
        bool isInMiniGame,
        bool alreadyOffline,
        bool isStoreOpen,
        int storeItemCount,
        bool isSafeZone,
        short mapNumber,
        int level,
        bool usesNonZenCurrency,
        int zen)
    {
        var effective = config ?? new();
        var maxHours = Math.Max(0, effective.MaxDurationHours);
        var minLevel = Math.Max(1, effective.MinimumLevel);
        var fee = Math.Max(0, effective.OpenFeeZen);
        var stopWhenSoldOut = effective.StopWhenSoldOut;

        static OfflineTradeDecision Deny(OfflineTradeDenialReason reason, int feeZen = 0)
            => new(false, reason, feeZen, 0, false);

        if (!isPlugInActive)
        {
            return Deny(OfflineTradeDenialReason.Disabled);
        }

        if (!hasCharacter)
        {
            return Deny(OfflineTradeDenialReason.NoCharacterSelected);
        }

        if (!isAlive)
        {
            return Deny(OfflineTradeDenialReason.NotAlive);
        }

        if (isInMiniGame)
        {
            return Deny(OfflineTradeDenialReason.InMiniGame);
        }

        if (alreadyOffline)
        {
            return Deny(OfflineTradeDenialReason.AlreadyOffline);
        }

        if (!isStoreOpen)
        {
            return Deny(OfflineTradeDenialReason.StoreNotOpen);
        }

        if (storeItemCount <= 0)
        {
            return Deny(OfflineTradeDenialReason.StoreEmpty);
        }

        if (effective.SafeZoneOnly && !isSafeZone)
        {
            return Deny(OfflineTradeDenialReason.NotInSafeZone);
        }

        if (effective.AllowedMapNumbers is { Count: > 0 } allowedMaps && !allowedMaps.Contains(mapNumber))
        {
            return Deny(OfflineTradeDenialReason.MapNotAllowed);
        }

        if (level < minLevel)
        {
            return Deny(OfflineTradeDenialReason.LevelTooLow);
        }

        if (!effective.AllowCoinCurrencies && usesNonZenCurrency)
        {
            return Deny(OfflineTradeDenialReason.CoinCurrenciesNotAllowed);
        }

        if (fee > 0 && zen < fee)
        {
            return Deny(OfflineTradeDenialReason.NotEnoughZen, fee);
        }

        return new(true, OfflineTradeDenialReason.None, fee, maxHours, stopWhenSoldOut);
    }

    /// <summary>Determines whether an <c>/offtrade</c> session has reached or exceeded its allowed duration.</summary>
    /// <param name="startedAtUtc">The session start time in UTC.</param>
    /// <param name="nowUtc">The current time in UTC.</param>
    /// <param name="maxDurationHours">Configured max duration in hours (<c>&lt;= 0</c> never expires).</param>
    /// <returns><c>true</c> if expired.</returns>
    public static bool IsExpired(DateTime startedAtUtc, DateTime nowUtc, int maxDurationHours)
        => maxDurationHours > 0 && (nowUtc - startedAtUtc) >= TimeSpan.FromHours(maxDurationHours);
}
