// <copyright file="IResetRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Limits;

/// <summary>The resets of HNMO itself, which go before those of <see cref="Resets.ResetFeaturePlugIn"/>.</summary>
public interface IResetRules
{
    /// <summary>Resets a character by the own rules of HNMO, if these are switched on.</summary>
    /// <param name="player">The player.</param>
    /// <returns><c>false</c> if they are switched off, so that the usual rules count.</returns>
    ValueTask<bool> TryResetAsync(Player player);
}
