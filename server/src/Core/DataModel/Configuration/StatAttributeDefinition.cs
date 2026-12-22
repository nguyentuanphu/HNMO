// <copyright file="StatAttributeDefinition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

/// <summary>
/// A stat which the characters of a class have.
/// </summary>
public partial class StatAttributeDefinition
{
    /// <summary>Gets or sets the base value.</summary>
    public float BaseValue { get; set; }

    /// <summary>Gets or sets a value indicating whether the player can increase the stat.</summary>
    public bool IncreasableByPlayer { get; set; }
}
