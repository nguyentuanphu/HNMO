// <copyright file="NpcDialogClosedPlugIn075.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.NPC;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Views.NPC;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows old clients that the dialog of a chaos machine is closed.</summary>
/// <param name="player">The player.</param>
/// <remarks>Unconfirmed: the other dialogs don't need it.</remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.NpcDialogClosedPlugIn075_Name), Description = nameof(PlugInResources.NpcDialogClosedPlugIn075_Description), ResourceType = typeof(PlugInResources))]
[Guid("BAC39AFE-F277-48FD-BB21-A3F905EE0E73")]
[MaximumClient(0, 255, ClientLanguage.Invariant)]
public class NpcDialogClosedPlugIn075(RemotePlayer player) : INpcDialogClosedPlugIn
{
    /// <inheritdoc />
    public ValueTask DialogClosedAsync(MonsterDefinition npc)
        => npc.NpcWindow == NpcWindow.ChaosMachine ? player.Connection.SendCraftingDialogClosed075Async() : default;
}
