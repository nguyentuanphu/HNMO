// <copyright file="SkillListViewPlugIn095.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Character;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows the skills of a character to the clients of the classic versions.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.SkillListViewPlugIn095_Name), Description = nameof(PlugInResources.SkillListViewPlugIn095_Description), ResourceType = typeof(PlugInResources))]
[Guid("60126898-8668-4774-B879-0F211CDD3617")]
[MinimumClient(0, 95, ClientLanguage.Invariant)]
public class SkillListViewPlugIn095(RemotePlayer player) : SkillListViewPlugInClassicBase(player)
{
    /// <inheritdoc />
    protected override ValueTask SendAddedAsync(byte index, ushort number) => this.Player.Connection.SendSkillAdded095Async(index, GetNumberAndLevel(number));

    /// <inheritdoc />
    protected override ValueTask SendRemovedAsync(byte index, ushort number) => this.Player.Connection.SendSkillRemoved095Async(index, GetNumberAndLevel(number));
}
