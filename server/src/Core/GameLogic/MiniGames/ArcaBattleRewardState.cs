// <copyright file="ArcaBattleRewardState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

/// <summary>Persisted collection of Arca Battle winner reward records.</summary>
public sealed class ArcaBattleRewardState
{
    /// <summary>Gets or sets reward records keyed by <c>{battleId}|{characterName}</c>.</summary>
    public Dictionary<string, ArcaBattleRewardRecord> Records { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
