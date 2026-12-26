// <copyright file="ShowItemCraftingPreviewExtendedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.NPC;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.GameLogic.Views.NPC;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows an extended client which craft the items are for, its chance and its price.</summary>
/// <param name="player">The player.</param>
/// <remarks>Unconfirmed: the number of no craft is 0.</remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowItemCraftingPreviewExtendedPlugIn_Name), Description = nameof(PlugInResources.ShowItemCraftingPreviewExtendedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("52076D2D-FBE5-441C-BFB8-C671ED1C1AF3")]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class ShowItemCraftingPreviewExtendedPlugIn(RemotePlayer player) : IShowItemCraftingPreviewPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowCraftingPreviewAsync(ItemCrafting? crafting, byte successRate, int price)
        => player.Connection.SendItemCraftingPreviewExtendedAsync(crafting?.Number ?? 0, successRate, (uint)Math.Max(0, price));
}
