// <copyright file="RespawnAfterDeathPlugIn075.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.World;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Views.World;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows the character after its death.</summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.RespawnAfterDeathPlugIn075_Name), Description = nameof(PlugInResources.RespawnAfterDeathPlugIn075_Description), ResourceType = typeof(PlugInResources))]
[Guid("FE2D99D4-CA19-4E94-BDF1-B51B463AD28A")]
[MaximumClient(0, 89, ClientLanguage.Invariant)]
public class RespawnAfterDeathPlugIn075(RemotePlayer player) : IRespawnAfterDeathPlugIn
{
    /// <inheritdoc />
    public ValueTask RespawnAsync() => player is { Attributes: { } attributes, SelectedCharacter: { } character }
        ? player.Connection.SendRespawnAfterDeath075Async(
            player.Position.X,
            player.Position.Y,
            (byte)player.GetMapNumber(),
            player.Rotation.ToPacketByte(),
            attributes.GetDisplayHealthShort(Stats.CurrentHealth),
            attributes.GetShort(Stats.CurrentMana),
            (uint)character.Experience,
            (uint)player.Money)
        : default;
}
