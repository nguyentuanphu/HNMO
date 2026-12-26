// <copyright file="PickupItemHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Picks up what lies on the ground.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.PickupItemHandlerPlugIn_Name), Description = nameof(PlugInResources.PickupItemHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("8BCB9D85-95AE-4611-AE64-E9CC801EC647")]
[MinimumClient(0, 97, ClientLanguage.Invariant)]
public class PickupItemHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly PickupItemAction _action = new();

    /// <inheritdoc />
    public override byte Key => PickupItemRequest.Code;

    /// <inheritdoc />
    public override bool IsEncryptionExpected => true;

    /// <inheritdoc />
    protected override int MinimumLength => PickupItemRequest.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => this._action.PickupItemAsync(player, ((PickupItemRequest)packet).ItemId);
}
