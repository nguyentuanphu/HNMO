// <copyright file="KanturuEnterRequestHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Handles the wish to enter the Kanturu event through the gateway.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.KanturuEnterRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.KanturuEnterRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("E6A3C9B2-5D84-4F10-9B42-8C7A0F3D5E19")]
[BelongsToGroup(KanturuGroupHandlerPlugIn.GroupKey)]
public class KanturuEnterRequestHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    private readonly KanturuGatewayAction _action = new();

    /// <inheritdoc />
    public override byte Key => KanturuEnterRequest.SubCode;

    /// <inheritdoc />
    protected override int MinimumLength => KanturuEnterRequest.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => this._action.TryEnterAsync(player);
}
