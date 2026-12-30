// <copyright file="RespawnAfterDeathExtendedPlugIn.cs" company="HNMO">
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
[Display(Name = nameof(PlugInResources.RespawnAfterDeathExtendedPlugIn_Name), Description = nameof(PlugInResources.RespawnAfterDeathExtendedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("91C636A7-6D92-4AC0-BAD5-859F60E5345F")]
[MinimumClient(106, 0, ClientLanguage.Invariant)]
public class RespawnAfterDeathExtendedPlugIn(RemotePlayer player) : IRespawnAfterDeathPlugIn
{
    /// <inheritdoc />
    public ValueTask RespawnAsync() => player is { Attributes: { } attributes, SelectedCharacter: { } character }
        ? player.Connection.SendRespawnAfterDeathExtendedAsync(
            player.Position.X,
            player.Position.Y,
            (byte)player.GetMapNumber(),
            player.Rotation.ToPacketByte(),
            attributes.GetDisplayHealthInteger(Stats.CurrentHealth),
            attributes.GetInteger(Stats.CurrentMana),
            attributes.GetInteger(Stats.CurrentShield),
            attributes.GetInteger(Stats.CurrentAbility),
            (ulong)character.Experience,
            (uint)player.Money)
        : default;
}
