// <copyright file="ItemPriceModifiers.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The properties which raise the price of an item.
/// </summary>
[Flags]
public enum ItemPriceModifiers
{
    /// <summary>Nothing raises the price.</summary>
    None = 0,

    /// <summary>The skill.</summary>
    Skill = 1,

    /// <summary>The luck option.</summary>
    Luck = 2,

    /// <summary>The additional option.</summary>
    Option = 4,

    /// <summary>Each wing option.</summary>
    Wing = 8,

    /// <summary>Each excellent option.</summary>
    Excellent = 16,

    /// <summary>All of them.</summary>
    All = Skill | Luck | Option | Wing | Excellent,
}
