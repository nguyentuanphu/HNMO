// <copyright file="VipOperationResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Vip;

/// <summary>Outcome of a VIP operation with optional quoted/pending details and EN/VI message.</summary>
/// <param name="Status">The operation status.</param>
/// <param name="MessageEn">English message.</param>
/// <param name="MessageVi">Vietnamese message.</param>
/// <param name="OperationId">Operation/payment identifier when applicable.</param>
/// <param name="OfferToken">Offer token (<c>"{levelId}:{days}"</c>) when applicable.</param>
/// <param name="FromUtc">Membership start timestamp when applicable.</param>
/// <param name="UntilUtc">Membership expiry timestamp when applicable.</param>
public sealed record VipOperationResult(
    VipOperationStatus Status,
    string MessageEn,
    string MessageVi,
    string? OperationId = null,
    string? OfferToken = null,
    DateTime? FromUtc = null,
    DateTime? UntilUtc = null)
{
    /// <summary>Gets a value indicating whether the operation completed cleanly (including idempotent replays).</summary>
    public bool Succeeded => this.Status is VipOperationStatus.Ok or VipOperationStatus.AlreadyCompleted;
}
