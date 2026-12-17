// <copyright file="PlayerShopOpenPacketHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.PlayerShop;

using System.Runtime.InteropServices;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.PlayerStore;
using HNMO.GameLogic.Views.PlayerShop;
using HNMO.Network.Packets.ClientToServer;
using HNMO.PlugIns;

/// <summary>
/// Packet handler which opens the player shop (3F 02).
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.PlayerShopOpenPacketHandlerPlugIn_Name), Description = nameof(PlugInResources.PlayerShopOpenPacketHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("6997E1D3-B722-40AE-8F71-A65BB4377529")]
[BelongsToGroup(StoreHandlerGroupPlugIn.GroupKey)]
internal class PlayerShopOpenPacketHandlerPlugIn : ISubPacketHandlerPlugIn
{
    private static readonly HnmoPacketRateLimiter RateLimiter = new(burst: 6, perSecond: 2.0);

    private readonly OpenStoreAction _openStoreAction = new();

    /// <inheritdoc/>
    public bool IsEncryptionExpected => true;

    /// <inheritdoc/>
    public byte Key => PlayerShopOpen.SubCode;

    /// <inheritdoc/>
    public async ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        if (!RateLimiter.TryTake(player))
        {
            await player.InvokeViewPlugInAsync<IPlayerShopOpenedPlugIn>(p => p.PlayerShopOpenFailedAsync()).ConfigureAwait(false);
            return;
        }

        PlayerShopOpen message = packet;
        var storeName = message.StoreName;

        // HNMO's account safety: opening the store may need the second password.
        if (GameLogic.PlugIns.AccountSafety.AccountSafetyPlugIn.Get(player.GameContext) is { } safety
            && await safety.RefuseAsync(player, GameLogic.PlugIns.AccountSafety.SafetyAction.PersonalStore).ConfigureAwait(false))
        {
            return;
        }

        await this._openStoreAction.OpenStoreAsync(player, storeName).ConfigureAwait(false);
    }
}