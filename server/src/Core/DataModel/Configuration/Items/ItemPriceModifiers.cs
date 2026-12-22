// <copyright file="ItemPriceModifiers.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration.Items;

/// <summary>
/// The parts of an item which modify its price.
/// </summary>
[Flags]
public enum ItemPriceModifiers
{
    /// <summary>Nothing modifies the price.</summary>
    None = 0,

    /// <summary>The skill.</summary>
    Skill = 1,

    /// <summary>The luck.</summary>
    Luck = 2,

    /// <summary>The option.</summary>
    Option = 4,

    /// <summary>The wing option.</summary>
    WingOption = 8,

    /// <summary>The excellent options.</summary>
    Excellent = 16,

    /// <summary>All of them.</summary>
    All = Skill | Luck | Option | WingOption | Excellent,
}
