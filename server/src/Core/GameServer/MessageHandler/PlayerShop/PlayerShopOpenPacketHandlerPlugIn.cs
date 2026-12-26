// <copyright file="PlayerShopOpenPacketHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.PlayerShop;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.PlayerStore;
using HNMO.GameLogic.Views.PlayerShop;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Opens the own store.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.PlayerShopOpenPacketHandlerPlugIn_Name), Description = nameof(PlugInResources.PlayerShopOpenPacketHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("6997E1D3-B722-40AE-8F71-A65BB4377529")]
[BelongsToGroup(StoreHandlerGroupPlugIn.GroupKey)]
public class PlayerShopOpenPacketHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    private readonly HnmoPacketRateLimiter _limiter = new(6, 2);
    private readonly OpenStoreAction _action = new();

    /// <inheritdoc />
    public override byte Key => PlayerShopOpen.SubCode;

    /// <inheritdoc />
    public override bool IsEncryptionExpected => true;

    /// <inheritdoc />
    protected override int MinimumLength => PlayerShopOpen.Length;

    /// <inheritdoc />
    protected override async ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        if (this._limiter.TryTake(player)
            && !await player.GameContext.Restrictions.RefuseLockedAsync(player, RestrictedAction.Store, null).ConfigureAwait(false))
        {
            await this._action.OpenStoreAsync(player, ((PlayerShopOpen)packet).StoreName).ConfigureAwait(false);
        }
        else
        {
            await player.InvokeViewPlugInAsync<IPlayerShopOpenedPlugIn>(x => x.PlayerShopOpenFailedAsync()).ConfigureAwait(false);
        }
    }
}
