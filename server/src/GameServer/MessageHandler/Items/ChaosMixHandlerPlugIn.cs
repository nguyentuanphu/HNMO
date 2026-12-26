// <copyright file="ChaosMixHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Items;

using System.Runtime.InteropServices;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Views.NPC;
using HNMO.GameServer.MessageHandler;
using HNMO.Network.Packets.ClientToServer;
using HNMO.PlugIns;

/// <summary>
/// Handler for chaos mix packets.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.ChaosMixHandlerPlugIn_Name), Description = nameof(PlugInResources.ChaosMixHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("0693e102-0adc-41e4-b0d4-ce22687b6dbb")]
internal class ChaosMixHandlerPlugIn : IPacketHandlerPlugIn
{
    private static readonly HnmoPacketRateLimiter RateLimiter = new(burst: 16, perSecond: 5.0);

    private readonly ItemCraftAction _mixAction = new();

    /// <inheritdoc/>
    public bool IsEncryptionExpected => false;

    /// <inheritdoc/>
    public byte Key => ChaosMachineMixRequest.Code;

    /// <inheritdoc/>
    public async ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        if (!RateLimiter.TryTake(player))
        {
            return;
        }

        if (packet.Length >= ChaosMachineMixRequestExtended.Length)
        {
            ChaosMachineMixRequestExtended extended = packet;
            if (extended.RunCount > 1)
            {
                await player.InvokeViewPlugInAsync<IShowItemCraftingResultPlugIn>(p => p.ShowResultAsync(CraftingResult.IncorrectMixItems, null)).ConfigureAwait(false);
                return;
            }

            await this._mixAction.MixItemsAsync(player, (short)extended.MixNumber, extended.SocketSlot).ConfigureAwait(false);
            return;
        }

        ChaosMachineMixRequest message = packet;

        short mixType;
        if (packet.Length == 3)
        {
            // Older versions (e.g. 0.75, 0.95d) don't provide a mix type identifier, so we have to infer the item crafting
            var crafting = this._mixAction.FindAppropriateCraftingByItems(player);
            if (crafting is null)
            {
                await player.InvokeViewPlugInAsync<IShowItemCraftingResultPlugIn>(p => p.ShowResultAsync(CraftingResult.IncorrectMixItems, null)).ConfigureAwait(false);
                return;
            }

            mixType = crafting.Number;
        }
        else
        {
            mixType = (byte)message.MixType;
        }

        var socketSlot = packet.Length > 4 ? message.SocketSlot : (byte)0;
        await this._mixAction.MixItemsAsync(player, mixType, socketSlot).ConfigureAwait(false);
    }
}