// <copyright file="GiftBoxLetter.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.GiftBox;

using HNMO.GameLogic.PlugIns.GiftCodes;

/// <summary>An account-owned message whose goods remain owed until delivery is proved.</summary>
/// <param name="Id">The stable host send identifier.</param>
/// <param name="AccountId">The recipient account, never supplied by a player request.</param>
/// <param name="TitleEn">The English title.</param>
/// <param name="TitleVi">The Vietnamese title.</param>
/// <param name="MessageEn">The English message.</param>
/// <param name="MessageVi">The Vietnamese message.</param>
/// <param name="Reward">A detached snapshot of promised items, Zen and coins.</param>
/// <param name="SentAtUtc">The original UTC send instant.</param>
/// <param name="ExpiresAtUtc">The optional UTC collection deadline.</param>
/// <param name="IsBound">Whether claimed items are bound (K3).</param>
/// <param name="GrantedBy">The admin login name who sent this gift (K3).</param>
/// <param name="Reason">The audit reason (K3).</param>
/// <param name="TargetCharacterId">Optional single-character target restriction (K3).</param>
public sealed record GiftBoxLetter(
    Guid Id,
    Guid AccountId,
    string TitleEn,
    string TitleVi,
    string MessageEn,
    string MessageVi,
    GiftCodeReward Reward,
    DateTime SentAtUtc,
    DateTime? ExpiresAtUtc,
    bool IsBound = true,
    string GrantedBy = "",
    string Reason = "",
    Guid? TargetCharacterId = null)
{
    /// <summary>Checks expiry without deleting or consuming the owed reward.</summary>
    /// <param name="nowUtc">The authoritative UTC instant.</param>
    /// <returns>Whether collection is past its optional deadline.</returns>
    public bool IsExpired(DateTime nowUtc) => this.ExpiresAtUtc is { } expiry && nowUtc >= expiry;
}
