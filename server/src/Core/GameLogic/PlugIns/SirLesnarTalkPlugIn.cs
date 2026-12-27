// <copyright file="SirLesnarTalkPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.NPC;

/// <summary>Handles Sir Lesnar (#584) NPC talk for Arca Battle status and entry.</summary>
[Guid("2d8b6f17-e4c3-4a95-9f20-6b71d5e8a3c4")]
[PlugIn]
[Display(Name = nameof(PlugInResources.SirLesnarTalkPlugIn_Name), Description = nameof(PlugInResources.SirLesnarTalkPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class SirLesnarTalkPlugIn : IPlayerTalkToNpcPlugIn
{
    private const short SirLesnarNpcNumber = 584;

    /// <inheritdoc />
    public async ValueTask PlayerTalksToNpcAsync(Player player, NonPlayerCharacter npc, NpcTalkEventArgs eventArgs)
    {
        if (eventArgs.HasBeenHandled || npc.Definition.Number != SirLesnarNpcNumber)
        {
            return;
        }

        eventArgs.HasBeenHandled = true;
        var msg = await player.GameContext.EventRules.HandleEventCommandAsync(player, "arcabattle").ConfigureAwait(false);
        player.Show<IShowMessageOfObjectPlugIn>(x => x.ShowMessageOfObjectAsync(msg, npc));
    }
}
