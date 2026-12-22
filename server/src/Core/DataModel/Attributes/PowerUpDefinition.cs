// <copyright file="PowerUpDefinition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Attributes;

/// <summary>
/// A power-up of an attribute.
/// </summary>
public partial class PowerUpDefinition
{
    /// <summary>Gets or sets the value of the boost.</summary>
    [MemberOfAggregate]
    public virtual PowerUpDefinitionValue? Boost { get; set; }
}
