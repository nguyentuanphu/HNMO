// <copyright file="KanturuInfoRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.MiniGames;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.MiniGames;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Handles the question at the gateway how the Kanturu event stands.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.KanturuInfoRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.KanturuInfoRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("D5F2B8A1-4C73-4E09-8A31-7B6F9E2C4D08")]
[BelongsToGroup(KanturuGroupHandlerPlugIn.GroupKey)]
public class KanturuInfoRequestHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    private readonly KanturuGatewayAction _action = new();

    /// <inheritdoc />
    public override byte Key => KanturuInfoRequest.SubCode;

    /// <inheritdoc />
    protected override int MinimumLength => KanturuInfoRequest.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => this._action.ShowInfoAsync(player);
}
