// <copyright file="RemoveVaultPinPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Vault;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Vault;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Removes the PIN of the vault.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.RemoveVaultPinPlugIn_Name), Description = nameof(PlugInResources.RemoveVaultPinPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("55ED4BC4-516F-490E-A065-B0150F2BD939")]
[BelongsToGroup(VaultLockGroupPlugIn.GroupKey)]
public class RemoveVaultPinPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    /// <summary>The length with a password of eight characters.</summary>
    private const int NeededLength = 14;

    private readonly RemoveVaultPinAction _action = new();

    /// <inheritdoc />
    public override byte Key => RemoveVaultPin.SubCode;

    /// <inheritdoc />
    protected override int MinimumLength => NeededLength;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => this._action.RemovePinAsync(player, ((RemoveVaultPin)packet).Password);
}
