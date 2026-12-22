// <copyright file="PowerUpDefinitionValue.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Attributes;

/// <summary>
/// The value of a boost.
/// </summary>
public partial class PowerUpDefinitionValue
{
    /// <summary>Gets or sets the highest value, if there is one.</summary>
    public float? MaximumValue { get; set; }
}
