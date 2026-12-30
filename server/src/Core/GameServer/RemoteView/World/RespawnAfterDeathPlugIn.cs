// <copyright file="RespawnAfterDeathPlugIn.cs" company="HNMO">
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
[Display(Name = nameof(PlugInResources.RespawnAfterDeathPlugIn_Name), Description = nameof(PlugInResources.RespawnAfterDeathPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("71CE460D-1025-45A2-94B7-46EC651A2664")]
[MinimumClient(2, 0, ClientLanguage.Invariant)]
public class RespawnAfterDeathPlugIn(RemotePlayer player) : IRespawnAfterDeathPlugIn
{
    /// <inheritdoc />
    public ValueTask RespawnAsync() => player is { Attributes: { } attributes, SelectedCharacter: { } character }
        ? player.Connection.SendRespawnAfterDeathAsync(
            player.Position.X,
            player.Position.Y,
            (byte)player.GetMapNumber(),
            player.Rotation.ToPacketByte(),
            attributes.GetDisplayHealthShort(Stats.CurrentHealth),
            attributes.GetShort(Stats.CurrentMana),
            attributes.GetShort(Stats.CurrentShield),
            attributes.GetShort(Stats.CurrentAbility),
            (ulong)character.Experience,
            (uint)player.Money)
        : default;
}
