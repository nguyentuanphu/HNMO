// <copyright file="RespawnAfterDeathPlugIn095.cs" company="HNMO">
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
[Display(Name = nameof(PlugInResources.RespawnAfterDeathPlugIn095_Name), Description = nameof(PlugInResources.RespawnAfterDeathPlugIn095_Description), ResourceType = typeof(PlugInResources))]
[Guid("02CBC7FF-73F1-4240-9859-AA1F6656E02C")]
[MinimumClient(0, 90, ClientLanguage.Invariant)]
public class RespawnAfterDeathPlugIn095(RemotePlayer player) : IRespawnAfterDeathPlugIn
{
    /// <inheritdoc />
    public ValueTask RespawnAsync() => player is { Attributes: { } attributes, SelectedCharacter: { } character }
        ? player.Connection.SendRespawnAfterDeath095Async(
            player.Position.X,
            player.Position.Y,
            (byte)player.GetMapNumber(),
            player.Rotation.ToPacketByte(),
            attributes.GetDisplayHealthShort(Stats.CurrentHealth),
            attributes.GetShort(Stats.CurrentMana),
            attributes.GetShort(Stats.CurrentAbility),
            (uint)character.Experience,
            (uint)player.Money)
        : default;
}
