// <copyright file="AvailableQuestsRequestHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Sends the quests which the opened NPC has for the player.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.AvailableQuestsRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.AvailableQuestsRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("12722085-06FE-4D03-848E-89180C017CDB")]
[BelongsToGroup(QuestGroupHandlerPlugIn.GroupKey)]
public class AvailableQuestsRequestHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => AvailableQuestsRequest.SubCode;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => player.InvokeViewPlugInAsync<IShowAvailableQuestsPlugIn>(x => x.ShowAvailableQuestsAsync());
}
