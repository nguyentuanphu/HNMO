// <copyright file="BaseBonusTerms.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The formulas for the excellent and the ancient bonus of one base value. Without a formula there is no bonus.
/// </summary>
/// <param name="Excellent">The formula of the excellent bonus.</param>
/// <param name="Ancient">The formula of the ancient bonus.</param>
/// <param name="AncientCountsLevelBonus">Whether the ancient bonus also depends on the bonus of the item level.</param>
public sealed record BaseBonusTerms(IBonusTerm? Excellent, IBonusTerm? Ancient, bool AncientCountsLevelBonus = false);
