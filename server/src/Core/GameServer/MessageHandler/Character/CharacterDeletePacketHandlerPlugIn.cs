// <copyright file="CharacterDeletePacketHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Deletes a character.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.CharacterDeletePacketHandlerPlugIn_Name), Description = nameof(PlugInResources.CharacterDeletePacketHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("5391D003-E244-42E8-AF30-33CB0654B66A")]
[BelongsToGroup(CharacterGroupHandlerPlugIn.GroupKey)]
public class CharacterDeletePacketHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    /// <summary>The length with the shortest security code, which has seven characters.</summary>
    private const int ShortLength = 21;

    private readonly DeleteCharacterAction _action = new();

    /// <inheritdoc />
    public override byte Key => DeleteCharacter.SubCode;

    /// <inheritdoc />
    protected override int MinimumLength => ShortLength;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        DeleteCharacter message = packet;
        return this._action.DeleteCharacterAsync(player, message.Name, message.SecurityCode);
    }
}
