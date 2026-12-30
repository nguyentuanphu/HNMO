// <copyright file="UpdateCharacterStatsPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Character;

using System.Runtime.InteropServices;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Views.Character;
using HNMO.Network.Packets.ServerToClient;
using HNMO.Network.PlugIns;
using HNMO.PlugIns;

/// <summary>
/// The default implementation of the <see cref="IUpdateCharacterStatsPlugIn"/> which is forwarding everything to the game client with specific data packets.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.UpdateCharacterStatsPlugIn_Name), Description = nameof(PlugInResources.UpdateCharacterStatsPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("6eb967c2-b5a2-4510-9d88-5eccc963a6ea")]
[MinimumClient(5, 0, ClientLanguage.Invariant)]
public class UpdateCharacterStatsPlugIn : IUpdateCharacterStatsPlugIn
{
    private readonly RemotePlayer _player;

    /// <summary>
    /// Initializes a new instance of the <see cref="UpdateCharacterStatsPlugIn"/> class.
    /// </summary>
    /// <param name="player">The player.</param>
    public UpdateCharacterStatsPlugIn(RemotePlayer player) => this._player = player;

    /// <inheritdoc/>
    public async ValueTask UpdateCharacterStatsAsync()
    {
        var connection = this._player.Connection;
        if (connection is null || this._player.Account is null)
        {
            return;
        }

        await connection.SendCharacterInformationAsync(
            this._player.Position.X,
            this._player.Position.Y,
            (byte)this._player.SelectedCharacter!.CurrentMap!.Number.ToUnsigned(),
            (ulong)this._player.SelectedCharacter.Experience,
            (ulong)this._player.GameServerContext.ExperienceTable.ExperienceForNextLevel((int)this._player.Attributes![Stats.Level]),
            this._player.SelectedCharacter.LevelUpPoints.ToUInt16Clamped(),
            this._player.Attributes[Stats.BaseStrength].ToUInt16Clamped(),
            this._player.Attributes[Stats.BaseAgility].ToUInt16Clamped(),
            this._player.Attributes[Stats.BaseVitality].ToUInt16Clamped(),
            this._player.Attributes[Stats.BaseEnergy].ToUInt16Clamped(),
            this._player.Attributes[Stats.CurrentHealth].ToShownHealth().ToUInt16Clamped(),
            this._player.Attributes[Stats.MaximumHealth].ToUInt16Clamped(),
            this._player.Attributes[Stats.CurrentMana].ToUInt16Clamped(),
            this._player.Attributes[Stats.MaximumMana].ToUInt16Clamped(),
            this._player.Attributes[Stats.CurrentShield].ToUInt16Clamped(),
            this._player.Attributes[Stats.MaximumShield].ToUInt16Clamped(),
            this._player.Attributes[Stats.CurrentAbility].ToUInt16Clamped(),
            this._player.Attributes[Stats.MaximumAbility].ToUInt16Clamped(),
            (uint)this._player.Money,
            this._player.SelectedCharacter.State.Convert(),
            this._player.SelectedCharacter.CharacterStatus.Convert(),
            (ushort)this._player.SelectedCharacter.UsedFruitPoints,
            this._player.SelectedCharacter.GetMaximumFruitPoints(),
            this._player.Attributes[Stats.BaseLeadership].ToUInt16Clamped(),
            (ushort)this._player.SelectedCharacter.UsedNegFruitPoints,
            this._player.SelectedCharacter.GetMaximumFruitPoints(),
            (byte)this._player.SelectedCharacter.InventoryExtensions,
            direction: this._player.Rotation.ToPacketByte())
            .ConfigureAwait(false);

        if (this._player.SelectedCharacter.CharacterClass!.IsMasterClass)
        {
            await this._player.InvokeViewPlugInAsync<IUpdateMasterStatsPlugIn>(p => p.SendMasterStatsAsync()).ConfigureAwait(false);
        }
    }
}