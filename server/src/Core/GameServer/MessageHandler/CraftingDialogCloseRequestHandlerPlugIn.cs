// <copyright file="CraftingDialogCloseRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Closes the window in which items are combined.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.CraftingDialogCloseRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.CraftingDialogCloseRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("1857513C-D09C-4E03-8BF4-F4EAD19EA60F")]
public class CraftingDialogCloseRequestHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly CloseNpcDialogAction _action = new();

    /// <inheritdoc />
    public override byte Key => CraftingDialogCloseRequest.Code;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => this._action.CloseNpcDialogAsync(player);
}
