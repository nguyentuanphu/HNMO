// <copyright file="NewPlayersInScopePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.World;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows players who come into sight.</summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.NewPlayersInScopePlugIn_Name), Description = nameof(PlugInResources.NewPlayersInScopePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("4CD64537-AE5F-4030-BCA1-7FA30EBFF6C6")]
[MinimumClient(5, 0, ClientLanguage.Invariant)]
public class NewPlayersInScopePlugIn(RemotePlayer player) : NewPlayersInScopePlugInWithShopBase(player)
{
    /// <inheritdoc />
    private protected override ValueTask SendAsync(ShownPlayer shown) => shown.Skin == 0 ? this.SendNormalAsync(shown) : this.SendTransformedAsync(shown);

    private ValueTask SendNormalAsync(ShownPlayer shown)
        => this.Player.Connection.SendPacketAsync(AddCharactersToScopeRef.GetRequiredSize(1, AddCharactersToScopeRef.CharacterDataRef.GetRequiredSize(shown.Effects.Length)), data =>
        {
            _ = new AddCharactersToScopeRef(data) { CharacterCount = 1 };
            var entry = new AddCharactersToScopeRef.CharacterDataRef(data[AddCharactersToScopeRef.GetRequiredSize(0, 0)..], false);
            entry.Id = shown.Id;
            entry.CurrentPositionX = shown.Position.X;
            entry.CurrentPositionY = shown.Position.Y;
            entry.TargetPositionX = shown.Target.X;
            entry.TargetPositionY = shown.Target.Y;
            entry.Rotation = shown.Rotation;
            entry.HeroState = shown.State;
            entry.Name = shown.Name;
            shown.Appearance.CopyTo(entry.Appearance);
            entry.EffectCount = (byte)shown.Effects.Length;
            for (var i = 0; i < shown.Effects.Length; i++)
            {
                var effect = entry[i];
                effect.Id = shown.Effects[i];
            }
        });

    private ValueTask SendTransformedAsync(ShownPlayer shown)
        => this.Player.Connection.SendPacketAsync(AddTransformedCharactersToScopeRef.GetRequiredSize(1, AddTransformedCharactersToScopeRef.CharacterDataRef.GetRequiredSize(shown.Effects.Length)), data =>
        {
            _ = new AddTransformedCharactersToScopeRef(data) { CharacterCount = 1 };
            var entry = new AddTransformedCharactersToScopeRef.CharacterDataRef(data[AddTransformedCharactersToScopeRef.GetRequiredSize(0, 0)..], false);
            entry.Id = shown.Id;
            entry.CurrentPositionX = shown.Position.X;
            entry.CurrentPositionY = shown.Position.Y;
            entry.TargetPositionX = shown.Target.X;
            entry.TargetPositionY = shown.Target.Y;
            entry.Rotation = shown.Rotation;
            entry.HeroState = shown.State;
            entry.Name = shown.Name;
            entry.Skin = shown.Skin;
            shown.Appearance.CopyTo(entry.Appearance);
            entry.EffectCount = (byte)shown.Effects.Length;
            for (var i = 0; i < shown.Effects.Length; i++)
            {
                var effect = entry[i];
                effect.Id = shown.Effects[i];
            }
        });
}
