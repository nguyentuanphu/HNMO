// <copyright file="ShowAreaSkillAnimationPlugIn095.cs" company="HNMO">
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
/// Shows classic clients skills which are used on a place.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowAreaSkillAnimationPlugIn095_Name), Description = nameof(PlugInResources.ShowAreaSkillAnimationPlugIn095_Description), ResourceType = typeof(PlugInResources))]
[Guid("553D9388-3648-4029-959E-F6D74399D51E")]
[MinimumClient(0, 95, ClientLanguage.Invariant)]
public class ShowAreaSkillAnimationPlugIn095(RemotePlayer player) : IShowAreaSkillAnimationPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowAreaSkillAnimationAsync(Player user, Skill skill, Point point, byte rotation)
        => player.Connection.SendAreaSkillAnimation095Async((byte)skill.Number, user.GetId(player), point.X, point.Y, rotation);
}
