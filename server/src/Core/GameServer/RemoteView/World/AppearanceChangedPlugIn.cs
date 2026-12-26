// <copyright file="AppearanceChangedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.World;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.World;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Shows that a player wears something else.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.AppearanceChangedPlugIn_Name), Description = nameof(PlugInResources.AppearanceChangedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("1D097399-D5AF-40DE-A97D-A812F13C2F20")]
public class AppearanceChangedPlugIn(RemotePlayer player) : IAppearanceChangedPlugIn
{
    private const byte NoItem = 0xFF;

    private const int SlotIndex = 1;

    /// <inheritdoc />
    public ValueTask AppearanceChangedAsync(Player changedPlayer, Item changedItem, byte itemSlot, bool isEquipped)
    {
        var item = player.ItemSerializer.GetData(changedItem).ToArray();
        if (!isEquipped)
        {
            item.AsSpan().Fill(NoItem);
        }

        // The slot and how it glows are there in both cases.
        item[SlotIndex] = (byte)((itemSlot << 4) | changedItem.GetGlowLevel());
        return player.Connection.SendPacketAsync(AppearanceChangedRef.GetRequiredSize(item.Length), data => item.CopyTo(new AppearanceChangedRef(data) { ChangedPlayerId = changedPlayer.GetId(player) }.ItemData));
    }
}
