// <copyright file="ItemDropEffect.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

/// <summary>
/// The effects of a drop.
/// </summary>
public enum ItemDropEffect
{
    /// <summary>No effect is defined.</summary>
    Undefined = 0,

    /// <summary>Fireworks.</summary>
    Fireworks = 1,

    /// <summary>Christmas fireworks.</summary>
    ChristmasFireworks = 2,

    /// <summary>The sound of a fanfare.</summary>
    FanfareSound = 3,

    /// <summary>A swirl.</summary>
    Swirl = 4,
}
