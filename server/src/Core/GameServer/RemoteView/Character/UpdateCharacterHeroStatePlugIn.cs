// <copyright file="UpdateCharacterHeroStatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Character;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Character;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows whether a player is a hero or an outlaw.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.UpdateCharacterHeroStatePlugIn_Name), Description = nameof(PlugInResources.UpdateCharacterHeroStatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("D1CE36D6-CBDD-4BCB-99C7-C7495D8597D9")]
public class UpdateCharacterHeroStatePlugIn(RemotePlayer player) : IUpdateCharacterHeroStatePlugIn
{
    /// <inheritdoc />
    public ValueTask UpdateCharacterHeroStateAsync(Player affectedPlayer)
        => affectedPlayer.SelectedCharacter is { } character
            ? player.Connection.SendHeroStateChangedAsync(affectedPlayer.GetId(player), (CharacterHeroState)character.State)
            : default;
}
