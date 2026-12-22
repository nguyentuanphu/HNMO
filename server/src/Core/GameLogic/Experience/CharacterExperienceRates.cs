// <copyright file="CharacterExperienceRates.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The experience rates of a character.
/// </summary>
/// <param name="Normal">The rate for normal experience.</param>
/// <param name="Master">The rate for master experience.</param>
/// <param name="Bonus">The bonus, which is added to either rate.</param>
public readonly record struct CharacterExperienceRates(float Normal, float Master, float Bonus)
{
    /// <summary>Gets the rate for a kind of experience, including the bonus.</summary>
    /// <param name="isMasterExperience">Whether it's master experience.</param>
    /// <returns>The rate.</returns>
    public float Of(bool isMasterExperience) => (isMasterExperience ? this.Master : this.Normal) + this.Bonus;
}
