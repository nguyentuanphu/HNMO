// <copyright file="DuelScore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Limits;

/// <summary>The score of a duel.</summary>
/// <param name="Requester">The points of the player who asked for the duel.</param>
/// <param name="Opponent">The points of the other player.</param>
public readonly record struct DuelScore(int Requester, int Opponent)
{
    /// <summary>Takes the entrance fee from both players, or from none if one can't pay.</summary>
    /// <param name="requesterMoney">The money of the player who asked for the duel.</param>
    /// <param name="opponentMoney">The money of the other player.</param>
    /// <param name="fee">The fee.</param>
    /// <returns>Whether both have paid, and their money after that.</returns>
    public static (bool Succeeded, int RequesterMoney, int OpponentMoney) PayFee(int requesterMoney, int opponentMoney, int fee)
        => requesterMoney >= fee && opponentMoney >= fee
            ? (true, requesterMoney - fee, opponentMoney - fee)
            : (false, requesterMoney, opponentMoney);

    /// <summary>Determines whether a player has won.</summary>
    /// <param name="maximumScore">The score which ends the duel.</param>
    /// <returns><c>true</c>, if the duel is over.</returns>
    public bool IsOver(int maximumScore) => this.Requester >= maximumScore || this.Opponent >= maximumScore;

    /// <summary>Adds a point for a kill.</summary>
    /// <param name="isKillOfRequester">If set to <c>true</c>, the player who asked for the duel has killed the other one.</param>
    /// <returns>The new score.</returns>
    public DuelScore Add(bool isKillOfRequester)
        => isKillOfRequester ? this with { Requester = this.Requester + 1 } : this with { Opponent = this.Opponent + 1 };
}
