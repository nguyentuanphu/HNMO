// <copyright file="ShowCreatedCharacterPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Character;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.Character;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets;
using HNMO.Network.Packets.ServerToClient;
using Character = HNMO.DataModel.Entities.Character;

/// <summary>Shows a new character in the list.</summary>
/// <param name="player">The player.</param>
/// <remarks>Missing: what the 22 bytes of the preview contain. They are 0.</remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowCreatedCharacterPlugIn_Name), Description = nameof(PlugInResources.ShowCreatedCharacterPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F5494592-FF7B-4F7F-B0C1-BD242A69FB8F")]
public class ShowCreatedCharacterPlugIn(RemotePlayer player) : IShowCreatedCharacterPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowCreatedCharacterAsync(Character character) => player.Connection.SendPacketAsync(CharacterCreationSuccessfulRef.Length, packet => _ = new CharacterCreationSuccessfulRef(packet)
    {
        Success = true,
        CharacterName = character.Name,
        CharacterSlot = character.CharacterSlot,
        Level = character.GetLevel(),
        Class = (CharacterClassNumber)(character.CharacterClass?.Number ?? 0),
        CharacterStatus = (byte)character.CharacterStatus,
    });
}
