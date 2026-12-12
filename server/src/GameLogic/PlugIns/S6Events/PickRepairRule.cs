// <copyright file="PickRepairRule.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.S6Events;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.Interfaces;

/// <summary>
/// K3: what a bound Jewel of Bless does when it repairs the Pandora Pick. The one place to change it.
/// Owner decision (12 Dec 2026): the repair doesn't bind the pick, and jewels mined with it are free. A bound jewel can
/// so turn into free mined jewels; the owner accepts this.
/// </summary>
internal static class PickRepairRule
{
    /// <summary>Gets a value indicating whether a bound repair jewel binds the pick.</summary>
    internal static bool BoundJewelBindsPick { get; } = false;

    /// <summary>Applies the rule to a repaired pick.</summary>
    /// <param name="boundJewel">The bound repair jewel's tag; <c>null</c> for a free jewel.</param>
    /// <param name="pick">The pick.</param>
    internal static void Apply(GiftItemTag? boundJewel, Item pick)
    {
        if (BoundJewelBindsPick)
        {
            BoundItemInheritance.BindResults(boundJewel, [pick], "PickRepair");
        }
    }
}
