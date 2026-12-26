// <copyright file="SetVaultPinPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Vault;

using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Vault;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Sets the PIN of the vault.</summary>
/// <remarks>The PIN is a number for the client, so one which starts with zeros gets shorter. It stays the same when the vault is opened with it.</remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.SetVaultPinPlugIn_Name), Description = nameof(PlugInResources.SetVaultPinPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("A4C4CD69-6E28-4088-B533-CD63589D3CCA")]
[BelongsToGroup(VaultLockGroupPlugIn.GroupKey)]
public class SetVaultPinPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    /// <summary>The length with a password of ten characters.</summary>
    private const int NeededLength = 16;

    private readonly SetVaultPinAction _action = new();

    /// <inheritdoc />
    public override byte Key => SetVaultPin.SubCode;

    /// <inheritdoc />
    protected override int MinimumLength => NeededLength;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        SetVaultPin message = packet;
        return this._action.SetPinAsync(player, message.Pin.ToString(CultureInfo.InvariantCulture), message.Password);
    }
}
