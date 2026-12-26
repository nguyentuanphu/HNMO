// <copyright file="IllusionTempleSkillUsageResultViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.MiniGames;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.MiniGames;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows that a skill of the Illusion Temple is used.</summary>
/// <remarks>Unconfirmed: the numbers of the result.</remarks>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.IllusionTempleSkillUsageResultViewPlugIn_Name), Description = nameof(PlugInResources.IllusionTempleSkillUsageResultViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("2D6A6B0E-3F8B-4B1A-9A0D-8E7C6B5A4F31")]
public class IllusionTempleSkillUsageResultViewPlugIn(RemotePlayer player) : IIllusionTempleSkillUsageResultViewPlugin
{
    /// <inheritdoc />
    public ValueTask ShowSkillUsageResultAsync(bool success, ushort skillNumber, ushort sourceId, ushort targetId)
        => player.Connection.SendIllusionTempleSkillUsageResultAsync(success ? (byte)1 : (byte)0, skillNumber, sourceId, targetId);
}
