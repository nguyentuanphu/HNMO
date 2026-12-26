// <copyright file="QuestStateListLegacyRequestHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Sends the state of the quests of old clients.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.QuestStateListLegacyRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.QuestStateListLegacyRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("C886C499-2DF4-48CE-BE8D-C1D6484C7C3D")]
[MinimumClient(0, 90, ClientLanguage.Invariant)]
public class QuestStateListLegacyRequestHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    /// <inheritdoc />
    public override byte Key => LegacyQuestStateRequest.Code;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => player.InvokeViewPlugInAsync<IQuestStateResponsePlugIn>(x => x.ShowQuestStateAsync(player.GetQuestState(QuestStateSetLegacyRequestHandlerPlugIn.QuestGroup)));
}
