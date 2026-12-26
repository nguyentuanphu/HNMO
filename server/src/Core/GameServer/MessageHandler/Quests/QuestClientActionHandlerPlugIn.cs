// <copyright file="QuestClientActionHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Quests;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Quests;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Notes that the client has done what the quest asks for.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.QuestClientActionHandlerPlugIn_Name), Description = nameof(PlugInResources.QuestClientActionHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("02F632AB-17E4-4B73-90DA-92FD5310B3CF")]
[BelongsToGroup(QuestGroupHandlerPlugIn.GroupKey)]
public class QuestClientActionHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    private readonly QuestClientAction _action = new();

    /// <inheritdoc />
    public override byte Key => QuestClientActionRequest.SubCode;

    /// <inheritdoc />
    protected override int MinimumLength => QuestClientActionRequest.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        QuestClientActionRequest message = packet;
        this._action.ClientAction(player, (short)message.QuestGroup, (short)message.QuestNumber);
        return default;
    }
}
