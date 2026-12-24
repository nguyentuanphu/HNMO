// <copyright file="CastleSiegeMachineTalkPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.NPC;

/// <summary>Opens the dialog of a siege machine.</summary>
/// <remarks>Missing: the identifier of the original plug-in, so this one is new.</remarks>
[Guid("316BBCDB-1192-40CD-A159-7E8D1A25F449")]
[PlugIn]
public class CastleSiegeMachineTalkPlugIn : IPlayerTalkToNpcPlugIn
{
    /// <inheritdoc />
    public ValueTask PlayerTalksToNpcAsync(Player player, NonPlayerCharacter npc, NpcTalkEventArgs eventArgs)
    {
        if (!eventArgs.HasBeenHandled && npc.Definition.Number is CastleSiegeBattle.AttackMachineNumber or CastleSiegeBattle.DefenseMachineNumber)
        {
            eventArgs.HasBeenHandled = true;
            CastleSiegePlugIn.GetContext(player.GameContext)?.Battle.OpenMachine(player, npc);
        }

        return default;
    }
}
