// <copyright file="IllusionTempleRewardRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.MiniGames;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.MiniGames;
using HNMO.GameServer.MessageHandler.MuHelper;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Gives the reward of the Illusion Temple, and brings the player away.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.IllusionTempleRewardRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.IllusionTempleRewardRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("8B4E6C2A-9A3D-4E7F-8C1B-2D5A6F9E0B3C")]
[BelongsToGroup(MuHelperGroupHandler.GroupKey)]
public class IllusionTempleRewardRequestHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => IllusionTempleRewardRequest.SubCode;

    /// <inheritdoc />
    protected override int MinimumLength => IllusionTempleRewardRequest.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
        => player.CurrentMiniGame is IllusionTempleGame game ? game.ClaimRewardAsync(player) : default;
}
