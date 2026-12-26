// <copyright file="PickupItemHandlerPlugIn075.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Items;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Picks up what lies on the ground with an old client.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.PickupItemHandlerPlugIn075_Name), Description = nameof(PlugInResources.PickupItemHandlerPlugIn075_Description), ResourceType = typeof(PlugInResources))]
[Guid("185512C3-F5B7-489F-A1C1-DF07146560A4")]
[MinimumClient(0, 75, ClientLanguage.Invariant)]
public class PickupItemHandlerPlugIn075 : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly PickupItemAction _action = new();

    /// <inheritdoc />
    public override byte Key => PickupItemRequest075.Code;

    /// <inheritdoc />
    protected override int MinimumLength => PickupItemRequest075.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => this._action.PickupItemAsync(player, ((PickupItemRequest075)packet).ItemId);
}
