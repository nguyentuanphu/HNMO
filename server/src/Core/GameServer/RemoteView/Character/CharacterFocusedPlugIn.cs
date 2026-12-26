// <copyright file="CharacterFocusedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Character;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.Character;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;
using Character = HNMO.DataModel.Entities.Character;

/// <summary>Shows which character the player looks at in the list.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.CharacterFocusedPlugIn_Name), Description = nameof(PlugInResources.CharacterFocusedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F6FA0149-3A2C-41C2-AEB1-94B647641FFB")]
public class CharacterFocusedPlugIn(RemotePlayer player) : ICharacterFocusedPlugIn
{
    /// <inheritdoc />
    public ValueTask CharacterFocusedAsync(Character character) => player.Connection.SendCharacterFocusedAsync(character.Name);
}
