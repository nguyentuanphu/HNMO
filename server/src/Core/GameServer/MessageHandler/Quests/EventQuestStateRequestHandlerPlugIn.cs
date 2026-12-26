// <copyright file="EventQuestStateRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Quests;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Views.Quest;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Sends the active quests of events.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.EventQuestStateRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.EventQuestStateRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("907FFFF8-0CF2-4DCD-931F-8AA17FE2EF3D")]
[BelongsToGroup(QuestGroupHandlerPlugIn.GroupKey)]
public class EventQuestStateRequestHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => EventQuestStateListRequest.SubCode;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => player.InvokeViewPlugInAsync<IQuestEventResponsePlugIn>(x => x.ShowActiveEventQuestsAsync());
}
