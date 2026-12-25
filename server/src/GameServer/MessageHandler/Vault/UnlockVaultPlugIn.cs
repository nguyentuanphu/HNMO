// <copyright file="UnlockVaultPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Vault;

using System.Runtime.InteropServices;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Vault;
using HNMO.Network.Packets.ClientToServer;
using HNMO.PlugIns;

/// <summary>
/// Packet handler for vault unlock packets (0x83, 0x00 identifier).
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.UnlockVaultPlugIn_Name), Description = nameof(PlugInResources.UnlockVaultPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("B035454B-8858-4F30-94CC-EFAAF868FEFE")]
[BelongsToGroup(VaultLockGroupPlugIn.GroupKey)]
internal class UnlockVaultPlugIn : ISubPacketHandlerPlugIn
{
    private readonly UnlockVaultAction _unlockVaultAction = new();

    /// <inheritdoc/>
    public bool IsEncryptionExpected => false;

    /// <inheritdoc/>
    public byte Key => UnlockVault.SubCode;

    /// <inheritdoc/>
    public async ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        if (packet.Length < 6)
        {
            // Shorter than the part which is always there. The rest may be missing, depending on the client.
            return;
        }

        string pin;

        void ExtractValues()
        {
            UnlockVaultRef message = packet.Span;
            pin = message.Pin.ToString();
        }

        ExtractValues();
        await this._unlockVaultAction.UnlockVaultAsync(player, pin).ConfigureAwait(false);
    }
}