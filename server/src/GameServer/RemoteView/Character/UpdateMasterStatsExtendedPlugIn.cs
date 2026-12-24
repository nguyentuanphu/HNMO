// <copyright file="UpdateMasterStatsExtendedPlugIn.cs" company="HNMO">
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
/// The extended implementation of the <see cref="IUpdateMasterStatsPlugIn"/> which is forwarding everything to the game client with specific data packets.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.UpdateMasterStatsExtendedPlugIn_Name), Description = nameof(PlugInResources.UpdateMasterStatsExtendedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("EF19E11B-AE26-44F0-AB3E-5ADD5CDEBC56")]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class UpdateMasterStatsExtendedPlugIn : IUpdateMasterStatsPlugIn
{
    private readonly RemotePlayer _player;

    /// <summary>
    /// Initializes a new instance of the <see cref="UpdateMasterStatsExtendedPlugIn"/> class.
    /// </summary>
    /// <param name="player">The player.</param>
    public UpdateMasterStatsExtendedPlugIn(RemotePlayer player) => this._player = player;

    /// <inheritdoc />
    public async ValueTask SendMasterStatsAsync()
    {
        var character = this._player.SelectedCharacter;
        var connection = this._player.Connection;
        if (character is null || this._player.Attributes is null || connection is null)
        {
            return;
        }

        await connection.SendMasterStatsUpdateExtendedAsync(
            (ushort)this._player.Attributes[Stats.MasterLevel],
            (ulong)character.MasterExperience,
            (ulong)this._player.GameServerContext.MasterExperienceTable.ExperienceForNextLevel((int)this._player.Attributes[Stats.MasterLevel]),
            (ushort)character.MasterLevelUpPoints,
            (uint)this._player.Attributes[Stats.MaximumHealth],
            (uint)this._player.Attributes[Stats.MaximumMana],
            (uint)this._player.Attributes[Stats.MaximumShield],
            (uint)this._player.Attributes[Stats.MaximumAbility]).ConfigureAwait(false);

        await this._player.InvokeViewPlugInAsync<IUpdateMasterSkillsPlugIn>(p => p.UpdateMasterSkillsAsync()).ConfigureAwait(false);
    }
}