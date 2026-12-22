// <copyright file="ServerExperienceRates.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The experience rates of the server.
/// </summary>
/// <param name="Normal">The rate for normal experience.</param>
/// <param name="Master">The rate for master experience.</param>
public readonly record struct ServerExperienceRates(float Normal, float Master)
{
    /// <summary>Gets the rate for a kind of experience.</summary>
    /// <param name="isMasterExperience">Whether it's master experience.</param>
    /// <returns>The rate.</returns>
    public float Of(bool isMasterExperience) => isMasterExperience ? this.Master : this.Normal;
}
