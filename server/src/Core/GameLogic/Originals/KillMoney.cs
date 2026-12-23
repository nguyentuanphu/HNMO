// <copyright file="KillMoney.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>Takes the rate of the server out of the experience of a kill. It stands in for the original file, which stays.</summary>
public sealed class KillMoney : IKillMoney
{
    /// <summary>Gets the instance.</summary>
    public static KillMoney Instance { get; } = new();

    /// <inheritdoc />
    public long GetExperienceForMoney(long gainedExperience, float serverRate)
        => serverRate > 0 && gainedExperience > 0 ? (long)Math.Round(gainedExperience / (double)serverRate) : gainedExperience;
}
