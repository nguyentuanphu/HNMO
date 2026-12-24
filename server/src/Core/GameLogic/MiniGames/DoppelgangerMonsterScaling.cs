// <copyright file="DoppelgangerMonsterScaling.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

/// <summary>How strong the monsters are for players up to a level.</summary>
/// <remarks>Each list begins with the value for one player, then for two, and so on. Beyond its end the last value counts.</remarks>
public class DoppelgangerMonsterScaling
{
    /// <summary>Gets or sets the highest level, together with the master level, for which this counts.</summary>
    public int MaximumPlayerLevel { get; set; }

    /// <summary>Gets or sets the factors of the level.</summary>
    public IList<float> LevelMultipliers { get; set; } = [];

    /// <summary>Gets or sets the factors of the health.</summary>
    public IList<float> HealthMultipliers { get; set; } = [];

    /// <summary>Gets or sets the factors of the damage.</summary>
    public IList<float> DamageMultipliers { get; set; } = [];

    /// <summary>Gets or sets the factors of the defense.</summary>
    public IList<float> DefenseMultipliers { get; set; } = [];
}
