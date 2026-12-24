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
}
