// <copyright file="CharacterCreatePacketHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Character;

using System.Runtime.InteropServices;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Character;
using HNMO.Network.Packets.ClientToServer;
using HNMO.PlugIns;

/// <summary>
/// Packet handler for character creation packets (0xF3, 0x01 identifier).
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.CharacterCreatePacketHandlerPlugIn_Name), Description = nameof(PlugInResources.CharacterCreatePacketHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("A26831DE-4D67-44CD-9434-12BDC4B07F47")]
[BelongsToGroup(CharacterGroupHandlerPlugIn.GroupKey)]
internal class CharacterCreatePacketHandlerPlugIn : ISubPacketHandlerPlugIn
{
    private static readonly HnmoPacketRateLimiter RateLimiter = new(burst: 8, perSecond: 3.0);

    private readonly CreateCharacterAction _createCharacterAction = new();

    /// <inheritdoc/>
    public bool IsEncryptionExpected => false;

    /// <inheritdoc/>
    public byte Key => 1;

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        if (packet.Length < CreateCharacter.Length)
        {
            return;
        }

        if (!RateLimiter.TryTake(player))
        {
            return;
        }

        CreateCharacter message = packet;
        await this._createCharacterAction.CreateCharacterAsync(player, message.Name, (byte)message.Class).ConfigureAwait(false);
    }
}