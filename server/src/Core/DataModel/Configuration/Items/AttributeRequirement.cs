// <copyright file="AttributeRequirement.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration.Items;

/// <summary>
/// A requirement of an attribute.
/// </summary>
public partial class AttributeRequirement
{
    /// <summary>Gets or sets the minimum value.</summary>
    public int MinimumValue { get; set; }

    /// <summary>Gets or sets the minimum item level, if there is one.</summary>
    public byte? MinimumItemLevel { get; set; }
}
