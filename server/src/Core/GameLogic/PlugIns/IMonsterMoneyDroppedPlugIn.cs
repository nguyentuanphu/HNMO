// <copyright file="IMonsterMoneyDroppedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.NPC;

/// <summary>Is called when a monster dropped money.</summary>
[Guid("6F2B8C1D-5E4A-4F9B-A3D7-0C1E2B3A4D5F")]
[PlugInPoint("Monster money dropped", "Is called when a monster dropped money.")]
public interface IMonsterMoneyDroppedPlugIn
{
    /// <summary>Is called when the money lies on the map.</summary>
    /// <param name="monster">The killed monster.</param>
    /// <param name="player">The player who may take the money.</param>
    /// <param name="droppedMoney">The money on the map.</param>
    /// <returns>The task.</returns>
    ValueTask MonsterMoneyDroppedAsync(AttackableNpcBase monster, Player player, DroppedMoney droppedMoney);
}
