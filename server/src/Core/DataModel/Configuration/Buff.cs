// <copyright file="Buff.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

/// <summary>
/// A magic effect with a range of levels.
/// </summary>
[Cloneable]
public partial class Buff
{
    /// <summary>Gets or sets the magic effect.</summary>
    [MemberOfAggregate]
    public virtual MagicEffectDefinition? MagicEffectDefinition { get; set; }

    /// <summary>Gets or sets the minimum level, if there is one.</summary>
    public int? MinimumLevel { get; set; }

    /// <summary>Gets or sets the maximum level, if there is one.</summary>
    public int? MaximumLevel { get; set; }
}
