// <copyright file="SkillListViewPlugIn075.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Character;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows the skills of a character to the oldest clients.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.SkillListViewPlugIn075_Name), Description = nameof(PlugInResources.SkillListViewPlugIn075_Description), ResourceType = typeof(PlugInResources))]
[Guid("D83A0CD8-AFEB-4782-8523-AF6D093D14CB")]
public class SkillListViewPlugIn075(RemotePlayer player) : SkillListViewPlugInClassicBase(player)
{
    /// <inheritdoc />
    protected override ValueTask SendAddedAsync(byte index, ushort number) => this.Player.Connection.SendSkillAdded075Async(index, GetNumberAndLevel(number));

    /// <inheritdoc />
    protected override ValueTask SendRemovedAsync(byte index, ushort number) => this.Player.Connection.SendSkillRemoved075Async(index, GetNumberAndLevel(number));
}
