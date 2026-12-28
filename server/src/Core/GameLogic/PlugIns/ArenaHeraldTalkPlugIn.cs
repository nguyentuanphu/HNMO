// <copyright file="ArenaHeraldTalkPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;

/// <summary>Handles Arena Herald (#900) NPC talk to open the Arena Travel dialog.</summary>
[Guid("d81f4c36-5a92-4e07-b3c8-1f6e2a9d7b54")]
[PlugIn]
[Display(Name = nameof(PlugInResources.ArenaHeraldTalkPlugIn_Name), Description = nameof(PlugInResources.ArenaHeraldTalkPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class ArenaHeraldTalkPlugIn : IPlayerTalkToNpcPlugIn
{
    private const short ArenaHeraldNpcNumber = 900;

    /// <inheritdoc />
    public async ValueTask PlayerTalksToNpcAsync(Player player, NonPlayerCharacter npc, NpcTalkEventArgs eventArgs)
    {
        if (eventArgs.HasBeenHandled || npc.Definition.Number != ArenaHeraldNpcNumber)
        {
            return;
        }

        eventArgs.HasBeenHandled = true;
        await player.InvokeViewPlugInAsync<IHnmoArenaTravelViewPlugIn>(x => x.ShowArenaTravelAsync("{\"open\":true}")).ConfigureAwait(false);
    }
}
