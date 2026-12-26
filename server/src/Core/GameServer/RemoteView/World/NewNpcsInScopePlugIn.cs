// <copyright file="NewNpcsInScopePlugIn.cs" company="HNMO">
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
/// <remarks>
/// Quirk: the packet with summoned monsters has place for five effects of each one. What they don't need stays at its end as
/// zeros, and with more effects nothing is sent. Unconfirmed: the number of effects of the others is always 0, because the
/// packet has no place for them.
/// </remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.NewNpcsInScopePlugIn_Name), Description = nameof(PlugInResources.NewNpcsInScopePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("35449477-0FBA-48CB-9371-F337433B0F9D")]
[MinimumClient(5, 0, ClientLanguage.Invariant)]
public class NewNpcsInScopePlugIn(RemotePlayer player) : NewNpcsInScopePlugInBase(player)
{
    private const int EffectsPerMonster = 5;

    /// <inheritdoc />
    private protected override ValueTask SendNpcsAsync(ShownNpc[] npcs)
        => this.Player.Connection.SendPacketAsync(AddNpcsToScopeRef.GetRequiredSize(npcs.Length), data =>
        {
            var packet = new AddNpcsToScopeRef(data) { NpcCount = (byte)npcs.Length };
            for (var i = 0; i < npcs.Length; i++)
            {
                var entry = packet[i];
                entry.Id = npcs[i].Id;
                entry.TypeNumber = (ushort)npcs[i].TypeNumber;
                entry.CurrentPositionX = npcs[i].Position.X;
                entry.CurrentPositionY = npcs[i].Position.Y;
                entry.TargetPositionX = npcs[i].Target.X;
                entry.TargetPositionY = npcs[i].Target.Y;
                entry.Rotation = npcs[i].Rotation;
            }
        });

    /// <inheritdoc />
    private protected override ValueTask SendSummonedAsync(ShownNpc[] monsters)
    {
        var size = AddSummonedMonstersToScopeRef.GetRequiredSize(monsters.Length, AddSummonedMonstersToScopeRef.SummonedMonsterDataRef.GetRequiredSize(EffectsPerMonster));
        return this.Player.Connection.SendPacketAsync(size, data =>
        {
            _ = new AddSummonedMonstersToScopeRef(data) { MonsterCount = (byte)monsters.Length };
            var rest = data[AddSummonedMonstersToScopeRef.GetRequiredSize(0, 0)..];
            foreach (var monster in monsters)
            {
                var entry = new AddSummonedMonstersToScopeRef.SummonedMonsterDataRef(rest, false);
                entry.Id = monster.Id;
                entry.TypeNumber = (ushort)monster.TypeNumber;
                entry.CurrentPositionX = monster.Position.X;
                entry.CurrentPositionY = monster.Position.Y;
                entry.TargetPositionX = monster.Target.X;
                entry.TargetPositionY = monster.Target.Y;
                entry.Rotation = monster.Rotation;
                entry.OwnerCharacterName = monster.Owner;
                entry.EffectCount = (byte)monster.Effects.Length;
                for (var i = 0; i < monster.Effects.Length; i++)
                {
                    var effect = entry[i];
                    effect.Id = monster.Effects[i];
                }

                rest = rest[entry.FinalSize..];
            }
        });
    }
}
