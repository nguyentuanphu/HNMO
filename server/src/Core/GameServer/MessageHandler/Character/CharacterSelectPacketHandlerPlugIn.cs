// <copyright file="CharacterSelectPacketHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Lets a character enter the world.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.CharacterSelectPacketHandlerPlugIn_Name), Description = nameof(PlugInResources.CharacterSelectPacketHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("82638A51-6C8E-46DF-9B4D-BF976D49A4A6")]
[BelongsToGroup(CharacterGroupHandlerPlugIn.GroupKey)]
public class CharacterSelectPacketHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    private readonly SelectCharacterAction _action = new();

    /// <inheritdoc />
    public override byte Key => SelectCharacter.SubCode;

    /// <inheritdoc />
    protected override int MinimumLength => SelectCharacter.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => this._action.SelectCharacterAsync(player, ((SelectCharacter)packet).Name);
}
