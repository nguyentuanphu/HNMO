// <copyright file="CastleSiegeLeverTalkPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.NPC;

/// <summary>Opens the dialog of a lever of the castle gates.</summary>
/// <remarks>Missing: the identifier of the original plug-in, so this one is new.</remarks>
[Guid("7CA4A7D6-340B-4EF3-9BA2-0A565FFA3E2B")]
[PlugIn]
public class CastleSiegeLeverTalkPlugIn : NpcTalkPlugInBase
{
    /// <inheritdoc />
    protected override short DefaultNpcNumber => CastleSiegeBattle.LeverNumber;

    /// <inheritdoc />
    protected override ValueTask AnswerAsync(Player player, NonPlayerCharacter npc, NpcTalkEventArgs eventArgs)
    {
        eventArgs.HasBeenHandled = true;
        CastleSiegePlugIn.GetContext(player.GameContext)?.Battle.OpenLever(player, npc);
        return default;
    }
}
