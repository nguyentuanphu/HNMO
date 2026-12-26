// <copyright file="ActiveQuestListRequestHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Sends the active quests.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.ActiveQuestListRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.ActiveQuestListRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("521ED931-BDB0-422E-8E8A-3CCB1BEB639C")]
[BelongsToGroup(QuestGroupHandlerPlugIn.GroupKey)]
public class ActiveQuestListRequestHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => ActiveQuestListRequest.SubCode;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => player.InvokeViewPlugInAsync<ICurrentlyActiveQuestsPlugIn>(x => x.ShowActiveQuestsAsync());
}
