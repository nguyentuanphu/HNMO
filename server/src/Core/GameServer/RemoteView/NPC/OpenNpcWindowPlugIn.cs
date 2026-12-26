// <copyright file="OpenNpcWindowPlugIn.cs" company="HNMO">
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

/// <summary>Opens the window of an NPC.</summary>
/// <param name="player">The player.</param>
/// <remarks>
/// Missing: the points for the family of the player, which are 0, because the game doesn't load them yet.
/// Unconfirmed: nothing is sent for a window which the packet doesn't know, such as the one of the guild master, which has its own view.
/// </remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.OpenNpcWindowPlugIn_Name), Description = nameof(PlugInResources.OpenNpcWindowPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("3D77D6EF-479C-45F6-8EC9-A7BB046D306A")]
public class OpenNpcWindowPlugIn(RemotePlayer player) : IOpenNpcWindowPlugIn
{
    /// <summary>A number which no window has.</summary>
    private const NpcWindowResponse.NpcWindow NoWindow = (NpcWindowResponse.NpcWindow)byte.MaxValue;

    /// <inheritdoc />
    public ValueTask OpenNpcWindowAsync(NpcWindow window)
    {
        if (window == NpcWindow.NpcDialog)
        {
            return player.Connection.SendOpenNpcDialogAsync((ushort)(player.OpenedNpc?.Definition.Number ?? 0), 0);
        }

        var known = window.ToClient(NoWindow);
        return known == NoWindow ? default : player.Connection.SendNpcWindowResponseAsync(known);
    }
}
