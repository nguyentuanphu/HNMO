// <copyright file="ShopPreset.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

/// <summary>The item level which the NPC shops sell weapons, shields and armor at, see <see cref="ShopPresets"/>.</summary>
public enum ShopPreset
{
    /// <summary>Everything +0.</summary>
    Original,

    /// <summary>+3 for the first items a player can use, +4 and +5 for the better ones.</summary>
    Starter,

    /// <summary>Everything +7.</summary>
    Balanced,

    /// <summary>Everything +9.</summary>
    Fun,
}
