// <copyright file="ConsumeItemHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Items;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Uses an item.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.ConsumeItemHandlerPlugIn_Name), Description = nameof(PlugInResources.ConsumeItemHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("53992288-0D11-49DF-98A3-2912B7616558")]
[MinimumClient(5, 0, ClientLanguage.Invariant)]
public class ConsumeItemHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly ItemConsumeAction _action = new();

    /// <inheritdoc />
    public override byte Key => ConsumeItemRequest.Code;

    /// <inheritdoc />
    public override bool IsEncryptionExpected => true;

    /// <inheritdoc />
    protected override int MinimumLength => ConsumeItemRequest.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        ConsumeItemRequest message = packet;
        var usage = message.FruitConsumption switch
        {
            ConsumeItemRequest.FruitUsage.AddPoints => FruitUsage.AddPoints,
            ConsumeItemRequest.FruitUsage.RemovePoints => FruitUsage.RemovePoints,
            _ => FruitUsage.Undefined,
        };
        return this._action.HandleConsumeRequestAsync(player, message.ItemSlot, message.TargetSlot, usage);
    }
}
