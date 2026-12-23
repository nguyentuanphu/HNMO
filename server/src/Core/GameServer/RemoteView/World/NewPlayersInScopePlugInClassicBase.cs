// <copyright file="NewPlayersInScopePlugInClassicBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.World;

using HNMO.GameLogic;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows players who come into sight to old clients.</summary>
/// <param name="player">The player who sees them.</param>
/// <remarks>Unconfirmed: the oldest client also gets the own character always as one who has just come to the map.</remarks>
public abstract class NewPlayersInScopePlugInClassicBase(RemotePlayer player) : NewPlayersInScopePlugInBase(player)
{
    /// <inheritdoc />
    protected override bool IsMarked(Player other) => ReferenceEquals(other, this.Player);

    /// <inheritdoc />
    private protected override ValueTask SendAsync(ShownPlayer shown) => shown.Skin == 0 ? this.SendNormalAsync(shown) : this.SendTransformedAsync(shown);

    /// <summary>Sends a player with the own shape.</summary>
    /// <param name="shown">What the packet shows.</param>
    /// <returns>The task.</returns>
    private protected abstract ValueTask SendNormalAsync(ShownPlayer shown);

    private ValueTask SendTransformedAsync(ShownPlayer shown)
        => this.Player.Connection.SendPacketAsync(AddTransformedCharactersToScope075Ref.GetRequiredSize(1), data =>
        {
            var packet = new AddTransformedCharactersToScope075Ref(data) { CharacterCount = 1 };
            var entry = packet[0];
            entry.Id = shown.Id;
            entry.CurrentPositionX = shown.Position.X;
            entry.CurrentPositionY = shown.Position.Y;
            entry.TargetPositionX = shown.Target.X;
            entry.TargetPositionY = shown.Target.Y;
            entry.Rotation = shown.Rotation;
            entry.HeroState = shown.State;
            entry.Name = shown.Name;
            entry.IsPoisoned = shown.Effects.Contains((byte)EffectNumbers.Poisoned);
            entry.IsIced = shown.Effects.Contains((byte)EffectNumbers.Iced);
            entry.IsDamageBuffed = shown.Effects.Contains((byte)EffectNumbers.GreaterDamage);
            entry.IsDefenseBuffed = shown.Effects.Contains((byte)EffectNumbers.GreaterDefense);
            entry.Skin = (byte)shown.Skin;
        });
}
