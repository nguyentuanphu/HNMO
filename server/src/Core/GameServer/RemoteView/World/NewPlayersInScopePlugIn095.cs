// <copyright file="NewPlayersInScopePlugIn095.cs" company="HNMO">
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
[Display(Name = nameof(PlugInResources.NewPlayersInScopePlugIn095_Name), Description = nameof(PlugInResources.NewPlayersInScopePlugIn095_Description), ResourceType = typeof(PlugInResources))]
[Guid("400ACDFB-7A75-4339-802C-758178DF8305")]
[MinimumClient(0, 95, ClientLanguage.Invariant)]
public class NewPlayersInScopePlugIn095(RemotePlayer player) : NewPlayersInScopePlugInClassicBase(player)
{
    /// <inheritdoc />
    private protected override ValueTask SendNormalAsync(ShownPlayer shown)
        => this.Player.Connection.SendPacketAsync(AddCharactersToScope095Ref.GetRequiredSize(1), data =>
        {
            var packet = new AddCharactersToScope095Ref(data) { CharacterCount = 1 };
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
            shown.Appearance.CopyTo(entry.Appearance);
        });
}
