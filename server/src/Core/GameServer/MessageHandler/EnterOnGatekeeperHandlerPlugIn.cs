// <copyright file="EnterOnGatekeeperHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Asks the gatekeeper to bring the player into the refuge.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.EnterOnGatekeeperHandlerPlugIn_Name), Description = nameof(PlugInResources.EnterOnGatekeeperHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("9133CB87-6776-48B8-987B-93806531B60C")]
[MinimumClient(3, 0, ClientLanguage.Invariant)]
[BelongsToGroup(NpcActionGroupHandlerPlugIn.GroupKey)]
public class EnterOnGatekeeperHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    private readonly EnterBalgassRefugeeAction _action = new();

    /// <inheritdoc />
    public override byte Key => EnterOnGatekeeperRequest.SubCode;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => this._action.TryEnterQuestMapAsync(player);
}
