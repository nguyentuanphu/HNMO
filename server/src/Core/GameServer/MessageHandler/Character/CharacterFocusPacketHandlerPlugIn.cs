// <copyright file="CharacterFocusPacketHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Notes which character a player has marked in its list.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.CharacterFocusPacketHandlerPlugIn_Name), Description = nameof(PlugInResources.CharacterFocusPacketHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("8687C77F-E26C-4510-AD85-E5F51305DE2A")]
[BelongsToGroup(CharacterGroupHandlerPlugIn.GroupKey)]
public class CharacterFocusPacketHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    private readonly FocusCharacterAction _action = new();

    /// <inheritdoc />
    public override byte Key => FocusCharacter.SubCode;

    /// <inheritdoc />
    protected override int MinimumLength => FocusCharacter.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => this._action.FocusCharacterAsync(player, ((FocusCharacter)packet).Name);
}
