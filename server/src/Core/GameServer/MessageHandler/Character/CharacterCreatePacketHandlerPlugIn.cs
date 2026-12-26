// <copyright file="CharacterCreatePacketHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Character;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Character;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Creates a character.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.CharacterCreatePacketHandlerPlugIn_Name), Description = nameof(PlugInResources.CharacterCreatePacketHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("A26831DE-4D67-44CD-9434-12BDC4B07F47")]
[BelongsToGroup(CharacterGroupHandlerPlugIn.GroupKey)]
public class CharacterCreatePacketHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    private readonly HnmoPacketRateLimiter _limiter = new(8, 3);
    private readonly CreateCharacterAction _action = new();

    /// <inheritdoc />
    public override byte Key => CreateCharacter.SubCode;

    /// <inheritdoc />
    protected override int MinimumLength => CreateCharacter.Length;

    /// <inheritdoc />
    protected override async ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        CreateCharacter message = packet;
        if (this._limiter.TryTake(player))
        {
            await this._action.CreateCharacterAsync(player, message.Name, (byte)message.Class).ConfigureAwait(false);
        }
    }
}
