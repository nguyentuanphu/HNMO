// <copyright file="ShowAreaSkillAnimationPlugIn075.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.World;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.World;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;
using HNMO.Pathfinding;

/// <summary>
/// Shows old clients skills which are used on a place.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowAreaSkillAnimationPlugIn075_Name), Description = nameof(PlugInResources.ShowAreaSkillAnimationPlugIn075_Description), ResourceType = typeof(PlugInResources))]
[Guid("DB239A54-A5BD-4796-A96C-50D247D288F3")]
public class ShowAreaSkillAnimationPlugIn075(RemotePlayer player) : IShowAreaSkillAnimationPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowAreaSkillAnimationAsync(Player user, Skill skill, Point point, byte rotation)
        => player.Connection.SendAreaSkillAnimation075Async((byte)skill.Number, user.GetId(player), point.X, point.Y, rotation);
}
