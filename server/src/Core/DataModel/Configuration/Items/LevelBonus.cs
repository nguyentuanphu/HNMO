// <copyright file="LevelBonus.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration.Items;

/// <summary>
/// The additional value at one item level.
/// </summary>
public partial class LevelBonus
{
    /// <summary>
    /// Initializes a new instance of the <see cref="LevelBonus"/> class.
    /// </summary>
    public LevelBonus()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="LevelBonus"/> class.
    /// </summary>
    /// <param name="level">The item level.</param>
    /// <param name="constantValue">The additional value.</param>
    public LevelBonus(int level, float constantValue)
    {
        this.Level = level;
        this.AdditionalValue = constantValue;
    }

    /// <summary>Gets or sets the item level.</summary>
    public int Level { get; set; }

    /// <summary>Gets or sets the additional value.</summary>
    public float AdditionalValue { get; set; }
}
