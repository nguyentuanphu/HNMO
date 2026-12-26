// <copyright file="CashShopOpenStateHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.CashShop;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.CashShop;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Opens or closes the cash shop.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.CashShopOpenStateHandlerPlugIn_Name), Description = nameof(PlugInResources.CashShopOpenStateHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("A2F0468D-EE44-4EE4-AD47-19A4792F65DB")]
[BelongsToGroup(CashShopGroupHandlerPlugIn.GroupKey)]
public class CashShopOpenStateHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    private readonly CashShopActions _actions = new();

    /// <inheritdoc />
    public override byte Key => CashShopOpenState.SubCode;

    /// <inheritdoc />
    protected override int MinimumLength => CashShopOpenState.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        CashShopOpenState message = packet;
        if (!message.IsClosed)
        {
            return this._actions.OpenAsync(player);
        }

        this._actions.Close(player);
        return default;
    }
}
