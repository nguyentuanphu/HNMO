// <copyright file="GensRewardRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Gens;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Gens;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Asks for the reward of the gens.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.GensRewardRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.GensRewardRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("9B3D7F52-E6A1-4C08-B74F-1A5C8E2D9036")]
[BelongsToGroup(GensGroupHandlerPlugIn.GroupKey)]
[MinimumClient(6, 0, ClientLanguage.Invariant)]
public class GensRewardRequestHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    private readonly GensActions _action = new();

    /// <inheritdoc />
    public override byte Key => GensRewardRequest.SubCode;

    /// <inheritdoc />
    protected override int MinimumLength => GensRewardRequest.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        GensRewardRequest message = packet;
        return this._action.RequestRewardAsync(player, message.GensType.ToGame());
    }
}
