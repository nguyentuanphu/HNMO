// <copyright file="UpdateCharacterStatsExtendedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Character;

using System.Runtime.InteropServices;
using HNMO.AttributeSystem;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Views.Character;
using HNMO.Network;
using HNMO.Network.Packets.ServerToClient;
using HNMO.Network.PlugIns;
using HNMO.PlugIns;

/// <summary>
/// The extended implementation of the <see cref="IUpdateCharacterStatsPlugIn"/> which is forwarding everything to the game client with specific data packets.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.UpdateCharacterStatsExtendedPlugIn_Name), Description = nameof(PlugInResources.UpdateCharacterStatsExtendedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("851C4579-FB3D-454C-A238-217542E8E6B8")]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class UpdateCharacterStatsExtendedPlugIn : IUpdateCharacterStatsPlugIn
{
    private static readonly AttributeDefinition[] BaseStats = [Stats.BaseStrength, Stats.BaseAgility, Stats.BaseVitality, Stats.BaseEnergy, Stats.BaseLeadership];

    private readonly RemotePlayer _player;

    /// <summary>
    /// Initializes a new instance of the <see cref="UpdateCharacterStatsExtendedPlugIn"/> class.
    /// </summary>
    /// <param name="player">The player.</param>
    public UpdateCharacterStatsExtendedPlugIn(RemotePlayer player) => this._player = player;

    /// <inheritdoc/>
    public async ValueTask UpdateCharacterStatsAsync()
    {
        var connection = this._player.Connection;
        if (connection is null || this._player.Account is null)
        {
            return;
        }

        var maxAttackSpeed = this._player.GameContext.Configuration.Attributes.FirstOrDefault(a => a == Stats.AttackSpeed)?.MaximumValue ?? 200;
        var character = this._player.SelectedCharacter!;
        var attributes = this._player.Attributes!;
        var map = character.CurrentMap!;
        var experienceForNextLevel = this._player.GameServerContext.ExperienceTable.ExperienceForNextLevel((int)attributes[Stats.Level]);

        // Written by hand instead of with the generated sender, to clear the packet first: its unused
        // byte 89 would keep what an earlier packet left in the reused output buffer.
        int WritePacket()
        {
            var length = CharacterInformationExtendedRef.Length;
            var span = connection.Output.GetSpan(length)[..length];
            span.Clear();
            _ = new CharacterInformationExtendedRef(span)
            {
                X = this._player.Position.X,
                Y = this._player.Position.Y,
                MapId = ShortExtensions.ToUnsigned(map.Number),
                CurrentExperience = (ulong)character.Experience,
                ExperienceForNextLevel = (ulong)experienceForNextLevel,
                LevelUpPoints = character.LevelUpPoints.ToUInt16Clamped(),
                Strength = attributes[Stats.BaseStrength].ToUInt16Clamped(),
                Agility = attributes[Stats.BaseAgility].ToUInt16Clamped(),
                Vitality = attributes[Stats.BaseVitality].ToUInt16Clamped(),
                Energy = attributes[Stats.BaseEnergy].ToUInt16Clamped(),
                Leadership = attributes[Stats.BaseLeadership].ToUInt16Clamped(),
                CurrentHealth = attributes[Stats.CurrentHealth].ToShownHealth(),
                MaximumHealth = (uint)attributes[Stats.MaximumHealth],
                CurrentMana = (uint)attributes[Stats.CurrentMana],
                MaximumMana = (uint)attributes[Stats.MaximumMana],
                CurrentShield = (uint)attributes[Stats.CurrentShield],
                MaximumShield = (uint)attributes[Stats.MaximumShield],
                CurrentAbility = (uint)attributes[Stats.CurrentAbility],
                MaximumAbility = (uint)attributes[Stats.MaximumAbility],
                Money = (uint)this._player.Money,
                HeroState = character.State.Convert(),
                Status = character.CharacterStatus.Convert(),
                UsedFruitPoints = (ushort)character.UsedFruitPoints,
                MaxFruitPoints = character.GetMaximumFruitPoints(),
                UsedNegativeFruitPoints = (ushort)character.UsedNegFruitPoints,
                MaxNegativeFruitPoints = character.GetMaximumFruitPoints(),
                AttackSpeed = (ushort)attributes[Stats.AttackSpeed],
                MagicSpeed = (ushort)attributes[Stats.MagicSpeed],
                MaximumAttackSpeed = (ushort)maxAttackSpeed,
                InventoryExtensions = (byte)character.InventoryExtensions,
                Resets = attributes[Stats.Resets].ToUInt16Clamped(),
                MapDiscriminator = map.GetDiscriminatorForClient(),
            };

            return length;
        }

        await connection.SendAsync(WritePacket).ConfigureAwait(false);
        await connection.SendLargeLevelUpPointsAsync(character.LevelUpPoints).ConfigureAwait(false);

        if (BaseStats.Any(stat => attributes[stat] > ushort.MaxValue))
        {
            // The packet above has only 16 bits for each of them; this one has 32 bits.
            await this._player.InvokeViewPlugInAsync<IUpdateCharacterBaseStatsPlugIn>(p => p.UpdateCharacterBaseStatsAsync()).ConfigureAwait(false);
        }

        if (character.CharacterClass!.IsMasterClass)
        {
            await this._player.InvokeViewPlugInAsync<IUpdateMasterStatsPlugIn>(p => p.SendMasterStatsAsync()).ConfigureAwait(false);
        }
    }
}