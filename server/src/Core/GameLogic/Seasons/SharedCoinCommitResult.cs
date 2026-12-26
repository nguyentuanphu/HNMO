// <copyright file="SharedCoinCommitResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Seasons;

/// <summary>The result of coordinating a player save with the canonical shared-coin store.</summary>
/// <param name="Outcome">The detailed two-phase outcome.</param>
/// <param name="IsSaved"><c>true</c> if the player's save completed and committed cleanly; otherwise, <c>false</c>.</param>
/// <param name="Gid">The prepared transaction GID if two-phase coordination started; otherwise, <c>null</c>.</param>
public readonly record struct SharedCoinCommitResult(SharedCoinCommitOutcome Outcome, bool IsSaved, string? Gid = null);
