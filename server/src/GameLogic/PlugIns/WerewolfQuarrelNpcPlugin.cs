// <copyright file="WerewolfQuarrelNpcPlugin.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Properties;
using HNMO.PlugIns;

/// <summary>
/// Handles talking to the Werewolf Quarrel NPC (407) in Crywolf Fortress, whose confirmation dialog
/// is opened by the client and answered with <c>EnterOnWerewolfRequest</c>.
/// </summary>
[Guid("F2EBEB05-28EB-4CC7-BDCC-3C890343D836")]
[PlugIn]
[Display(Name = nameof(PlugInResources.WerewolfQuarrelNpcPlugin_Name), Description = nameof(PlugInResources.WerewolfQuarrelNpcPlugin_Description), ResourceType = typeof(PlugInResources))]
public class WerewolfQuarrelNpcPlugin : NpcTalkPlugInBase
{
    /// <summary>
    /// The number of the 'Werewolf Quarrel' NPC in Crywolf Fortress.
    /// </summary>
    internal const short WerewolfQuarrelNumber = 407;

    /// <inheritdoc />
    public override short DefaultNpcNumber => WerewolfQuarrelNumber;

    /// <inheritdoc />
    protected override ValueTask PlayerTalksToConfiguredNpcAsync(Player player, NonPlayerCharacter npc, NpcTalkEventArgs eventArgs)
    {
        // The client opens the confirmation dialog itself, so no server talk packet or "not implemented" notice is sent.
        eventArgs.HasBeenHandled = true;
        eventArgs.LeavesDialogOpen = true;
        return ValueTask.CompletedTask;
    }
}
