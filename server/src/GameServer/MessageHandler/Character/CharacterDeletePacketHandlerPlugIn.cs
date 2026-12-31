// <copyright file="CharacterDeletePacketHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Character;

using System.Runtime.InteropServices;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Character;
using HNMO.Network.Packets.ClientToServer;
using HNMO.PlugIns;

/// <summary>
/// Packet handler for character delete packets (0xF3, 0x02 identifier).
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.CharacterDeletePacketHandlerPlugIn_Name), Description = nameof(PlugInResources.CharacterDeletePacketHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("5391D003-E244-42E8-AF30-33CB0654B66A")]
[BelongsToGroup(CharacterGroupHandlerPlugIn.GroupKey)]
internal class CharacterDeletePacketHandlerPlugIn : ISubPacketHandlerPlugIn
{
    private readonly DeleteCharacterAction _deleteCharacterAction = new();

    /// <inheritdoc/>
    public bool IsEncryptionExpected => false;

    /// <inheritdoc/>
    public byte Key => 2;

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        if (packet.Length < 14)
        {
            // Shorter than the part which is always there. The rest may be missing, depending on the client.
            return;
        }

        if (!PasswordCheckLimit.TryTake(player))
        {
            return;
        }

        DeleteCharacter message = packet;
        await this._deleteCharacterAction.DeleteCharacterAsync(player, message.Name, message.SecurityCode).ConfigureAwait(false);
    }
}