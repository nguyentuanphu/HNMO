// <copyright file="QuestProceedRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Quests;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Quests;
using HNMO.GameLogic.Views.Quest;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Accepts or refuses a quest in the dialog.</summary>
/// <remarks>Unconfirmed: if any quest of the group is active, the client is only told about that one.</remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.QuestProceedRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.QuestProceedRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("D3773016-F156-4481-B080-A8C087444B78")]
[BelongsToGroup(QuestGroupHandlerPlugIn.GroupKey)]
public class QuestProceedRequestHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    private readonly QuestStartAction _action = new();

    /// <inheritdoc />
    public override byte Key => QuestProceedRequest.SubCode;

    /// <inheritdoc />
    protected override int MinimumLength => QuestProceedRequest.Length;

    /// <inheritdoc />
    protected override async ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        QuestProceedRequest message = packet;
        var (group, number) = ((short)message.QuestGroup, (short)message.QuestNumber);
        switch (message.ProceedAction)
        {
            case QuestProceedRequest.QuestProceedAction.AcceptQuest when player.GetQuestState(group)?.ActiveQuest is { } active:
                await player.InvokeViewPlugInAsync<IQuestStartedPlugIn>(x => x.QuestStartedAsync(active)).ConfigureAwait(false);
                break;
            case QuestProceedRequest.QuestProceedAction.AcceptQuest:
                await this._action.StartQuestAsync(player, group, number).ConfigureAwait(false);
                break;
            case QuestProceedRequest.QuestProceedAction.RefuseQuest when player.GetQuest(group, number) is { } quest:
                await player.InvokeViewPlugInAsync<IQuestStepInfoPlugIn>(x => x.ShowQuestStepInfoAsync(group, quest.RefuseNumber)).ConfigureAwait(false);
                break;
            default:
                break;
        }
    }
}
