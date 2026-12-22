// <copyright file="StoreKind.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.NPC;

/// <summary>
/// The kinds of item lists.
/// </summary>
public enum StoreKind
{
    /// <summary>The items of a merchant.</summary>
    Normal = 0,

    /// <summary>The items in the chaos machine.</summary>
    ChaosMachine = 3,

    /// <summary>The items after a pet couldn't be brought back.</summary>
    ResurrectionFailed = 5,
}
