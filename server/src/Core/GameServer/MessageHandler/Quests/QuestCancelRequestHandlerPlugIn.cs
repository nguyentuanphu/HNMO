// <copyright file="QuestCancelRequestHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Cancels a quest.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.QuestCancelRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.QuestCancelRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("996E33ED-14B7-4165-9E6C-AE583974D0B7")]
[BelongsToGroup(QuestGroupHandlerPlugIn.GroupKey)]
public class QuestCancelRequestHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    private readonly QuestCancelAction _action = new();

    /// <inheritdoc />
    public override byte Key => QuestCancelRequest.SubCode;

    /// <inheritdoc />
    protected override int MinimumLength => QuestCancelRequest.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        QuestCancelRequest message = packet;
        return this._action.CancelQuestAsync(player, (short)message.QuestGroup, (short)message.QuestNumber);
    }
}
