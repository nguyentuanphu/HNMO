// <copyright file="PartyExperienceMember.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// A party member who takes part in the experience of a kill.
/// </summary>
/// <param name="ClassNumber">The number of the character class.</param>
/// <param name="TotalLevel">The total level.</param>
/// <param name="GameRate">The rate of the server for the kind of experience the member gains.</param>
/// <param name="CharacterRate">The rate of the member for this kind of experience, including the bonus.</param>
/// <param name="Range">The random range of the member.</param>
/// <param name="Adjust">An optional adjustment of the share, for example by events.</param>
public sealed record PartyExperienceMember(
    int ClassNumber,
    float TotalLevel,
    float GameRate,
    float CharacterRate,
    RandomExperienceRange Range,
    Func<double, double>? Adjust = null)
{
    /// <summary>Gets the share before any adjustment. It's calculated in single precision.</summary>
    /// <param name="perLevel">The experience for each level.</param>
    /// <returns>The share.</returns>
    internal double GetShare(float perLevel) => perLevel * this.TotalLevel * this.GameRate * this.CharacterRate;
}
