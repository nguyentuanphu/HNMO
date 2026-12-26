// <copyright file="ShowAreaSkillAnimationPlugIn.cs" company="HNMO">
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
/// Shows skills which are used on a place.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowAreaSkillAnimationPlugIn_Name), Description = nameof(PlugInResources.ShowAreaSkillAnimationPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("4CC09CDD-55A3-4191-94FC-B8E684B87CAC")]
[MinimumClient(3, 0, ClientLanguage.Invariant)]
public class ShowAreaSkillAnimationPlugIn(RemotePlayer player) : IShowAreaSkillAnimationPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowAreaSkillAnimationAsync(Player user, Skill skill, Point point, byte rotation)
        => player.Connection.SendAreaSkillAnimationAsync((ushort)skill.Number, user.GetId(player), point.X, point.Y, rotation);
}
