// <copyright file="StatLimits.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Attributes;

/// <summary>
/// Limits of the values of a character.
/// </summary>
public static class StatLimits
{
    /// <summary>
    /// The largest base stat a host or game master can enter: up to here, the attribute system counts every single point.
    /// </summary>
    public const int MaximumBaseStat = 16_777_216;
}
