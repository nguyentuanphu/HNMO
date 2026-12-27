// <copyright file="AntiCheatFlagResult.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.AntiCheat;

/// <summary>The answer of a bot-like play check.</summary>
/// <param name="IsFlagged">Whether the player is flagged for the host's review.</param>
/// <param name="Reason">The reason in English.</param>
/// <param name="ReasonVi">The reason in Vietnamese.</param>
public readonly record struct AntiCheatFlagResult(bool IsFlagged, string Reason, string ReasonVi)
{
    /// <summary>Gets the answer for a player who isn't flagged.</summary>
    public static AntiCheatFlagResult None => new(false, string.Empty, string.Empty);

    /// <summary>Takes the answer apart without the Vietnamese text.</summary>
    /// <param name="isFlagged">Whether the player is flagged.</param>
    /// <param name="reason">The reason in English.</param>
    public void Deconstruct(out bool isFlagged, out string reason)
    {
        isFlagged = this.IsFlagged;
        reason = this.Reason;
    }
}
