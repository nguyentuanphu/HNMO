// <copyright file="QuestCompletionRequestHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Completes a quest.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.QuestCompletionRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.QuestCompletionRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("CB8A33FA-0060-43E2-92F7-BE4BC23FE0B8")]
[BelongsToGroup(QuestGroupHandlerPlugIn.GroupKey)]
public class QuestCompletionRequestHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    private readonly QuestCompletionAction _action = new();

    /// <inheritdoc />
    public override byte Key => QuestCompletionRequest.SubCode;

    /// <inheritdoc />
    protected override int MinimumLength => QuestCompletionRequest.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        QuestCompletionRequest message = packet;
        return this._action.CompleteQuestAsync(player, (short)message.QuestGroup, (short)message.QuestNumber);
    }
}
