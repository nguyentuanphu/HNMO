// <copyright file="IllusionTempleSkillEndedViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.MiniGames;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.MiniGames;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows that a skill of the Illusion Temple has ended.</summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.IllusionTempleSkillEndedViewPlugIn_Name), Description = nameof(PlugInResources.IllusionTempleSkillEndedViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("7A1B2C3D-4E5F-4A6B-8C9D-0E1F2A3B4C5D")]
public class IllusionTempleSkillEndedViewPlugIn(RemotePlayer player) : IIllusionTempleSkillEndedViewPlugin
{
    /// <inheritdoc />
    public ValueTask ShowSkillEndedAsync(ushort skillNumber, ushort objectId)
        => player.Connection.SendIllusionTempleSkillEndedAsync(skillNumber, objectId);
}
