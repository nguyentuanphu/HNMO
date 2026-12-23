// <copyright file="IEventDropSource.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.NPC;

/// <summary>An event whose monsters drop something else than usual.</summary>
internal interface IEventDropSource
{
    /// <summary>Gets what a killed monster drops. It's called once for each of them.</summary>
    /// <param name="monster">The monster.</param>
    /// <returns>The items; there is no money.</returns>
    IEnumerable<Item> TakeDrops(AttackableNpcBase monster);
}
