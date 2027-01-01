// <copyright file="AccountBlock.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Limits;

/// <summary>Why and how long somebody can't log in, be played or chat.</summary>
/// <param name="Reason">The reason in English.</param>
/// <param name="VietnameseReason">The reason in Vietnamese.</param>
/// <param name="Issuer">Who blocked it.</param>
/// <param name="End">The end in UTC; <c>null</c> if it never ends.</param>
public sealed record AccountBlock(string Reason, string VietnameseReason, string Issuer, DateTime? End)
{
    /// <summary>Gets what is blocked.</summary>
    public BlockKind Kind { get; init; }

    /// <summary>Gets when this moderation record was issued (UTC).</summary>
    public DateTime IssuedAtUtc { get; init; }

    /// <summary>Gets who lifted this moderation record early, if lifted.</summary>
    public string? LiftedBy { get; init; }

    /// <summary>Gets when this moderation record was lifted early (UTC), if lifted.</summary>
    public DateTime? LiftedAtUtc { get; init; }

    /// <summary>Gets the reason this moderation record was lifted early, if lifted.</summary>
    public string? LiftReason { get; init; }

    /// <summary>Gets a value indicating whether this moderation record was lifted early.</summary>
    public bool IsLifted => this.LiftedAtUtc.HasValue;

    /// <summary>Gets the short non-secret fingerprint of the host key used to hash an address or device target, if applicable.</summary>
    public string? KeyId { get; init; }
}
