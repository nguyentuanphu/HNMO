// <copyright file="GatekeeperNpcPlugin.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Resets;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Leaves the talk with the gatekeeper open, without a window.</summary>
[Guid("1B7BCA14-3124-4550-94B4-3FFCEE1FD55A")]
[PlugIn]
[Display(Name = nameof(PlugInResources.GatekeeperNpcPlugin_Name), Description = nameof(PlugInResources.GatekeeperNpcPlugin_Description), ResourceType = typeof(PlugInResources))]
public class GatekeeperNpcPlugin : IPlayerTalkToNpcPlugIn
{
    private const short NpcNumber = 408;

    /// <inheritdoc />
    public ValueTask PlayerTalksToNpcAsync(Player player, NonPlayerCharacter npc, NpcTalkEventArgs eventArgs)
    {
        if (!eventArgs.HasBeenHandled && npc.Definition.Number == NpcNumber)
        {
            (eventArgs.HasBeenHandled, eventArgs.LeavesDialogOpen) = (true, true);
        }

        return default;
    }
}
