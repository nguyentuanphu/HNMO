// <copyright file="QuestStateRequestHandlerPlugIn.cs" company="HNMO">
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
using Microsoft.Extensions.Logging;

/// <summary>Sends the state of a quest.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.QuestStateRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.QuestStateRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("AEA553A5-06A7-43D6-9A59-7C64AAC768C7")]
[BelongsToGroup(QuestGroupHandlerPlugIn.GroupKey)]
public class QuestStateRequestHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => QuestStateRequest.SubCode;

    /// <inheritdoc />
    protected override int MinimumLength => QuestStateRequest.Length;

    /// <inheritdoc />
    protected override async ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        QuestStateRequest message = packet;
        if (player.GetQuestState((short)message.QuestGroup, (short)message.QuestNumber) is { } state)
        {
            await player.InvokeViewPlugInAsync<IQuestStateResponsePlugIn>(x => x.ShowQuestStateAsync(state)).ConfigureAwait(false);
        }
        else
        {
            player.Logger.LogError("{Player} asks for the quest {Group}/{Quest}, which isn't active.", player.Name, message.QuestGroup, message.QuestNumber);
        }
    }
}
