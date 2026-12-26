// <copyright file="CrywolfInfoRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.MiniGames;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Asks how the fight for Crywolf stands.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.CrywolfInfoRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.CrywolfInfoRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("A8C3F517-2B6D-4E90-9F4A-1D7E3C5B8A26")]
[BelongsToGroup(CrywolfGroupHandlerPlugIn.GroupKey)]
public class CrywolfInfoRequestHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => CrywolfInfoRequest.SubCode;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
        => CrywolfPlugIn.GetContext(player.GameContext)?.ShowCurrentStateAsync(player) ?? default;
}
