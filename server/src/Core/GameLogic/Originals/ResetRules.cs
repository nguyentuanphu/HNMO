// <copyright file="ResetRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.GameLogic.Limits;

/// <summary>A stand-in for the resets of HNMO: they are switched off.</summary>
public sealed class ResetRules : IResetRules
{
    /// <summary>Gets the only instance.</summary>
    public static ResetRules Instance { get; } = new();

    /// <inheritdoc />
    public ValueTask<bool> TryResetAsync(Player player) => new(false);
}
