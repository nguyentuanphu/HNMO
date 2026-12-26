// <copyright file="NewPlayersInScopeExtendedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.World;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows players who come into sight, with their speed.</summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.NewPlayersInScopeExtendedPlugIn_Name), Description = nameof(PlugInResources.NewPlayersInScopeExtendedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("83E30752-501E-4A40-9698-9A5097825C30")]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class NewPlayersInScopeExtendedPlugIn(RemotePlayer player) : NewPlayersInScopePlugInWithShopBase(player)
{
    /// <inheritdoc />
    private protected override ValueTask SendAsync(ShownPlayer shown) => shown.Skin == 0 ? this.SendNormalAsync(shown) : this.SendTransformedAsync(shown);

    private ValueTask SendNormalAsync(ShownPlayer shown)
        => this.Player.Connection.SendPacketAsync(AddCharacterToScopeExtendedRef.GetRequiredSize(shown.Appearance.Length + 1 + shown.Effects.Length), data =>
        {
            var entry = new AddCharacterToScopeExtendedRef(data);
            entry.Id = shown.Id;
            entry.CurrentPositionX = shown.Position.X;
            entry.CurrentPositionY = shown.Position.Y;
            entry.TargetPositionX = shown.Target.X;
            entry.TargetPositionY = shown.Target.Y;
            entry.Rotation = shown.Rotation;
            entry.HeroState = shown.State;
            entry.Name = shown.Name;
            entry.AttackSpeed = shown.AttackSpeed;
            entry.MagicSpeed = shown.MagicSpeed;
            shown.Appearance.CopyTo(entry.AppearanceAndEffects);
            entry.AppearanceAndEffects[shown.Appearance.Length] = (byte)shown.Effects.Length;
            shown.Effects.CopyTo(entry.AppearanceAndEffects[(shown.Appearance.Length + 1)..]);
        });

    private ValueTask SendTransformedAsync(ShownPlayer shown)
        => this.Player.Connection.SendPacketAsync(AddTransformedCharacterToScopeExtendedRef.GetRequiredSize(shown.Appearance.Length + 1 + shown.Effects.Length), data =>
        {
            var entry = new AddTransformedCharacterToScopeExtendedRef(data);
            entry.CharacterCount = 1;
            entry.Id = shown.Id;
            entry.CurrentPositionX = shown.Position.X;
            entry.CurrentPositionY = shown.Position.Y;
            entry.TargetPositionX = shown.Target.X;
            entry.TargetPositionY = shown.Target.Y;
            entry.Rotation = shown.Rotation;
            entry.HeroState = shown.State;
            entry.Name = shown.Name;
            entry.Skin = shown.Skin;
            shown.Appearance.CopyTo(entry.AppearanceAndEffects);
            entry.AppearanceAndEffects[shown.Appearance.Length] = (byte)shown.Effects.Length;
            shown.Effects.CopyTo(entry.AppearanceAndEffects[(shown.Appearance.Length + 1)..]);
        });
}
