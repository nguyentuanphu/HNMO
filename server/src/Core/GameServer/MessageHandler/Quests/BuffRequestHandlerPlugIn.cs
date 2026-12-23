// <copyright file="BuffRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Quests;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Quests;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Asks the opened NPC for its help.</summary>
[PlugIn]
[Guid("98F31A99-33CE-46FF-98BF-B66EF509C277")]
[BelongsToGroup(QuestGroupHandlerPlugIn.GroupKey)]
public class BuffRequestHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    private readonly NpcBuffRequestAction _action = new();

    /// <inheritdoc />
    public override byte Key => NpcBuffRequest.SubCode;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => this._action.RequestBuffAsync(player);
}
