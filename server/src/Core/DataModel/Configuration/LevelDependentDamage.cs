// <copyright file="LevelDependentDamage.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

/// <summary>
/// A damage which depends on a level.
/// </summary>
[Cloneable]
public partial class LevelDependentDamage
{
    /// <summary>Gets or sets the level.</summary>
    public int Level { get; set; }

    /// <summary>Gets or sets the damage.</summary>
    public int Damage { get; set; }
}
