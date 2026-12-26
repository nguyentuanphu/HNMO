// <copyright file="ShowSkillAnimationPlugIn095.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.World;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Shows classic clients skills which are used on somebody.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowSkillAnimationPlugIn095_Name), Description = nameof(PlugInResources.ShowSkillAnimationPlugIn095_Description), ResourceType = typeof(PlugInResources))]
[Guid("105E727A-A8B5-4050-B6FE-1CC5F5DDC9E4")]
[MinimumClient(0, 95, ClientLanguage.Invariant)]
public class ShowSkillAnimationPlugIn095(RemotePlayer player) : ShowSkillAnimationPlugInBase(player)
{
    /// <inheritdoc />
    protected override ValueTask SendAsync(ushort skill, ushort attacker, ushort target, bool effectApplied)
        => this.Player.Connection.SendSkillAnimation095Async((byte)skill, attacker, target, effectApplied);
}
