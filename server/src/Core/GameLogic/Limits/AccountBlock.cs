// <copyright file="AccountBlock.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Limits;

/// <summary>Why and how long an account can't log in.</summary>
/// <param name="Reason">The reason in English.</param>
/// <param name="VietnameseReason">The reason in Vietnamese.</param>
/// <param name="Issuer">Who blocked it.</param>
/// <param name="End">The end; <c>null</c> if it never ends.</param>
public sealed record AccountBlock(string Reason, string VietnameseReason, string Issuer, DateTime? End);
