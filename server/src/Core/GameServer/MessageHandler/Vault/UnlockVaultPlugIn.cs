// <copyright file="UnlockVaultPlugIn.cs" company="HNMO">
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

/// <summary>Opens the vault with its PIN.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.UnlockVaultPlugIn_Name), Description = nameof(PlugInResources.UnlockVaultPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("B035454B-8858-4F30-94CC-EFAAF868FEFE")]
[BelongsToGroup(VaultLockGroupPlugIn.GroupKey)]
public class UnlockVaultPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    /// <summary>The client sends more, but only the PIN counts.</summary>
    private const int NeededLength = 6;

    private readonly UnlockVaultAction _action = new();

    /// <inheritdoc />
    public override byte Key => UnlockVault.SubCode;

    /// <inheritdoc />
    protected override int MinimumLength => NeededLength;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => this._action.UnlockVaultAsync(player, ((UnlockVault)packet).Pin.ToString(CultureInfo.InvariantCulture));
}
