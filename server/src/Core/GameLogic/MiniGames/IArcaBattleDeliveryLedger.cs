// <copyright file="IArcaBattleDeliveryLedger.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

/// <summary>
/// Persists the fixed Arca Battle delivery key alongside the reward grant itself,
/// enabling automatic reconciliation of <see cref="ArcaBattleRewardStatus.Unknown"/> records on restart.
/// </summary>
public interface IArcaBattleDeliveryLedger
{
    /// <summary>Checks whether <paramref name="deliveryKey"/> was persisted with a delivered reward.</summary>
    /// <param name="deliveryKey">The fixed delivery key.</param>
    /// <returns><c>true</c> if present, <c>false</c> if absent, or <c>null</c> if lookup is unavailable.</returns>
    bool? ContainsKey(string deliveryKey);

    /// <summary>Persists <paramref name="deliveryKey"/> in the same save as <paramref name="saveReward"/>.</summary>
    /// <param name="deliveryKey">The fixed delivery key.</param>
    /// <param name="saveReward">Action performing the reward write; return <c>true</c> when written, <c>false</c> when refused (e.g. bag full).</param>
    /// <returns><c>true</c> if the reward and key were saved together.</returns>
    bool SaveRewardWithKey(string deliveryKey, Func<bool> saveReward);
}
