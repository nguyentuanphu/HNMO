// <copyright file="ImperialGuardianMonsterScaling.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

/// <summary>How much stronger monsters, gates and statues of the Imperial Guardian are for players up to a level.</summary>
public class ImperialGuardianMonsterScaling
{
    /// <summary>Gets or sets the highest level of a player, together with its master level.</summary>
    public int MaximumPlayerLevel { get; set; }

    /// <summary>Gets or sets the factor of the level.</summary>
    public float LevelMultiplier { get; set; } = 1;

    /// <summary>Gets or sets the factor of the health.</summary>
    public float HealthMultiplier { get; set; } = 1;

    /// <summary>Gets or sets the factor of the damage.</summary>
    public float DamageMultiplier { get; set; } = 1;

    /// <summary>Gets or sets the factor of the defense.</summary>
    public float DefenseMultiplier { get; set; } = 1;
}
