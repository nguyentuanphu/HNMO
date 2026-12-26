// <copyright file="ChaosMixHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Items;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Views.NPC;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Combines the items in the window of an NPC. An old client doesn't say what it wants, so the items tell it.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.ChaosMixHandlerPlugIn_Name), Description = nameof(PlugInResources.ChaosMixHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("0693E102-0ADC-41E4-B0D4-CE22687B6DBB")]
public class ChaosMixHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private const int HeadLength = 3;

    private readonly HnmoPacketRateLimiter _limiter = new(16, 5);
    private readonly ItemCraftAction _action = new();

    /// <inheritdoc />
    public override byte Key => ChaosMachineMixRequest.Code;

    /// <inheritdoc />
    protected override async ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        if (!this._limiter.TryTake(player))
        {
            return;
        }

        if (packet.Length > HeadLength)
        {
            var socketSlot = packet.Length > HeadLength + 1 ? packet.Span[HeadLength + 1] : (byte)0;
            await this._action.MixItemsAsync(player, packet.Span[HeadLength], socketSlot).ConfigureAwait(false);
        }
        else if (this._action.FindAppropriateCraftingByItems(player) is { } crafting)
        {
            await this._action.MixItemsAsync(player, crafting.Number, 0).ConfigureAwait(false);
        }
        else
        {
            await player.InvokeViewPlugInAsync<IShowItemCraftingResultPlugIn>(x => x.ShowResultAsync(CraftingResult.IncorrectMixItems, null)).ConfigureAwait(false);
        }
    }
}
