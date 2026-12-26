// <copyright file="SkillStageUpdatePlugInPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.World;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.World;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Shows how far a skill is charged.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.SkillStageUpdatePlugInPlugIn_Name), Description = nameof(PlugInResources.SkillStageUpdatePlugInPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("9EE927BA-E82B-46DC-872B-F8B5F646A4A5")]
public class SkillStageUpdatePlugInPlugIn(RemotePlayer player) : IShowSkillStageUpdatePlugIn
{
    /// <inheritdoc />
    public ValueTask UpdateSkillStageAsync(IAttacker attacker, short skillNumber, byte stageNumber)
        => player.Connection.SendSkillStageUpdateAsync(attacker.GetId(player), stageNumber, (byte)skillNumber);
}
