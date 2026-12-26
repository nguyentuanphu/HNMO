// <copyright file="QuestSelectRequestHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Chooses a quest in the dialog.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.QuestSelectRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.QuestSelectRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("EF771EB5-9BC6-4DF3-BB0E-EADAB4295292")]
[BelongsToGroup(QuestGroupHandlerPlugIn.GroupKey)]
public class QuestSelectRequestHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    private const int NeededLength = 8;

    private readonly QuestSelectAction _action = new();

    /// <inheritdoc />
    public override byte Key => QuestSelectRequest.SubCode;

    /// <inheritdoc />
    protected override int MinimumLength => NeededLength;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        QuestSelectRequest message = packet;
        return this._action.SelectQuestAsync(player, (short)message.QuestGroup, (short)message.QuestNumber);
    }
}
