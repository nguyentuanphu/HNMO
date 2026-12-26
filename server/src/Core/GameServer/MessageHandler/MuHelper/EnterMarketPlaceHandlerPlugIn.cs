// <copyright file="EnterMarketPlaceHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.MuHelper;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Goes to the market, or back.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.EnterMarketPlace_Name), Description = nameof(PlugInResources.EnterMarketPlace_Description), ResourceType = typeof(PlugInResources))]
[Guid("5E028DCF-A5AF-40A0-B958-2DEB38AAE4BC")]
[BelongsToGroup(MuHelperGroupHandler.GroupKey)]
public class EnterMarketPlaceHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    private readonly EnterMarketPlaceAction _action = new();

    /// <inheritdoc />
    public override byte Key => EnterMarketPlaceRequest.SubCode;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => this._action.WarpToMarketPlaceAsync(player);
}
