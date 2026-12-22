// <copyright file="IDamageAdjustment.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Changes the finished damage before it is split into health and shield damage.
/// </summary>
public interface IDamageAdjustment
{
    /// <summary>Changes the damage.</summary>
    /// <param name="damage">The damage so far.</param>
    /// <param name="attack">The attack.</param>
    /// <returns>The new damage.</returns>
    int Adjust(int damage, Attack attack);
}
