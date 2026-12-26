// <copyright file="NewNpcsInScopePlugIn095.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.World;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows monsters and other characters of the game which come into sight.</summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.NewNpcsInScopePlugIn095_Name), Description = nameof(PlugInResources.NewNpcsInScopePlugIn095_Description), ResourceType = typeof(PlugInResources))]
[Guid("ECCD99EB-425D-4C9B-8F04-2711BA7A4C1E")]
[MinimumClient(0, 95, ClientLanguage.Invariant)]
public class NewNpcsInScopePlugIn095(RemotePlayer player) : NewNpcsInScopePlugInBase(player)
{
    /// <inheritdoc />
    private protected override ValueTask SendNpcsAsync(ShownNpc[] npcs)
        => this.Player.Connection.SendPacketAsync(AddNpcsToScope095Ref.GetRequiredSize(npcs.Length), data =>
        {
            var packet = new AddNpcsToScope095Ref(data) { NpcCount = (byte)npcs.Length };
            for (var i = 0; i < npcs.Length; i++)
            {
                var entry = packet[i];
                entry.Id = npcs[i].Id;
                entry.TypeNumber = (byte)npcs[i].TypeNumber;
                entry.CurrentPositionX = npcs[i].Position.X;
                entry.CurrentPositionY = npcs[i].Position.Y;
                entry.TargetPositionX = npcs[i].Target.X;
                entry.TargetPositionY = npcs[i].Target.Y;
                entry.Rotation = npcs[i].Rotation;
                entry.IsPoisoned = npcs[i].Effects.Contains((byte)EffectNumbers.Poisoned);
                entry.IsIced = npcs[i].Effects.Contains((byte)EffectNumbers.Iced);
                entry.IsDamageBuffed = npcs[i].Effects.Contains((byte)EffectNumbers.GreaterDamage);
                entry.IsDefenseBuffed = npcs[i].Effects.Contains((byte)EffectNumbers.GreaterDefense);
            }
        });

    /// <inheritdoc />
    private protected override ValueTask SendSummonedAsync(ShownNpc[] monsters)
        => this.Player.Connection.SendPacketAsync(AddSummonedMonstersToScope095Ref.GetRequiredSize(monsters.Length), data =>
        {
            var packet = new AddSummonedMonstersToScope095Ref(data) { MonsterCount = (byte)monsters.Length };
            for (var i = 0; i < monsters.Length; i++)
            {
                var entry = packet[i];
                entry.Id = monsters[i].Id;
                entry.TypeNumber = (byte)monsters[i].TypeNumber;
                entry.CurrentPositionX = monsters[i].Position.X;
                entry.CurrentPositionY = monsters[i].Position.Y;
                entry.TargetPositionX = monsters[i].Target.X;
                entry.TargetPositionY = monsters[i].Target.Y;
                entry.Rotation = monsters[i].Rotation;
                entry.IsPoisoned = monsters[i].Effects.Contains((byte)EffectNumbers.Poisoned);
                entry.IsIced = monsters[i].Effects.Contains((byte)EffectNumbers.Iced);
                entry.IsDamageBuffed = monsters[i].Effects.Contains((byte)EffectNumbers.GreaterDamage);
                entry.IsDefenseBuffed = monsters[i].Effects.Contains((byte)EffectNumbers.GreaterDefense);
                entry.OwnerCharacterName = monsters[i].Owner;
            }
        });
}
