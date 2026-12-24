// <copyright file="UpdateMasterStatsPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Character;

using System.Runtime.InteropServices;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Views.Character;
using HNMO.Network.Packets.ServerToClient;
using HNMO.PlugIns;

/// <summary>
/// The default implementation of the <see cref="IUpdateMasterStatsPlugIn"/> which is forwarding everything to the game client with specific data packets.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.UpdateMasterStatsPlugIn_Name), Description = nameof(PlugInResources.UpdateMasterStatsPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("41b27ec2-5bc6-4acf-b395-ddf9e81a3611")]
public class UpdateMasterStatsPlugIn : IUpdateMasterStatsPlugIn
{
    private readonly RemotePlayer _player;

    /// <summary>
    /// Initializes a new instance of the <see cref="UpdateMasterStatsPlugIn"/> class.
    /// </summary>
    /// <param name="player">The player.</param>
    public UpdateMasterStatsPlugIn(RemotePlayer player) => this._player = player;

    /// <inheritdoc />
    public async ValueTask SendMasterStatsAsync()
    {
        var character = this._player.SelectedCharacter;
        var connection = this._player.Connection;
        if (character is null || this._player.Attributes is null || connection is null)
        {
            return;
        }

        await connection.SendMasterStatsUpdateAsync(
            (ushort)this._player.Attributes[Stats.MasterLevel],
            (ulong)character.MasterExperience,
            (ulong)this._player.GameServerContext.MasterExperienceTable.ExperienceForNextLevel((int)this._player.Attributes[Stats.MasterLevel]),
            (ushort)character.MasterLevelUpPoints,
            this._player.Attributes[Stats.MaximumHealth].ToUInt16Clamped(),
            this._player.Attributes[Stats.MaximumMana].ToUInt16Clamped(),
            this._player.Attributes[Stats.MaximumShield].ToUInt16Clamped(),
            this._player.Attributes[Stats.MaximumAbility].ToUInt16Clamped()).ConfigureAwait(false);

        await this._player.InvokeViewPlugInAsync<IUpdateMasterSkillsPlugIn>(p => p.UpdateMasterSkillsAsync()).ConfigureAwait(false);
    }
}