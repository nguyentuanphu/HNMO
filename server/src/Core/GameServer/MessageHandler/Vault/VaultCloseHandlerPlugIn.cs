// <copyright file="VaultCloseHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Vault;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Closes the vault.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.VaultCloseHandlerPlugIn_Name), Description = nameof(PlugInResources.VaultCloseHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("7859931F-3341-4BD7-91AD-1B0B03F11198")]
public class VaultCloseHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly CloseNpcDialogAction _action = new();

    /// <inheritdoc />
    public override byte Key => VaultClosed.Code;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => this._action.CloseNpcDialogAsync(player);
}
