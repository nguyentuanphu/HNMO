// <copyright file="CashShopTestSpeedUpTracker.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

using System.Collections.Concurrent;

/// <summary>Tracks accounts that have used the test speed-up so cash-shop gifting can be conservatively restricted.</summary>
public static class CashShopTestSpeedUpTracker
{
    private static readonly ConcurrentDictionary<Guid, byte> MarkedAccounts = new();

    /// <summary>Marks <paramref name="accountId"/> as having used the test speed-up.</summary>
    /// <param name="accountId">The account identifier.</param>
    public static void MarkUsed(Guid accountId) => MarkedAccounts[accountId] = 1;

    /// <summary>Checks whether <paramref name="accountId"/> has used the test speed-up.</summary>
    /// <param name="accountId">The account identifier.</param>
    /// <returns><c>true</c> if marked; otherwise, <c>false</c>.</returns>
    public static bool HasUsed(Guid accountId) => MarkedAccounts.ContainsKey(accountId);

    /// <summary>Clears the test speed-up marker for <paramref name="accountId"/>.</summary>
    /// <param name="accountId">The account identifier.</param>
    public static void Clear(Guid accountId) => MarkedAccounts.TryRemove(accountId, out _);

    /// <summary>Clears all recorded markers for tests.</summary>
    public static void ResetForTests() => MarkedAccounts.Clear();
}
